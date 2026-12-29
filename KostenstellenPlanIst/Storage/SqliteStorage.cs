using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using PlanIst.Model;

namespace PlanIst.Storage
{
    /// <summary>
    /// Speichert den Datenbestand der Desktop-App in einer lokalen SQLite-Datenbank (eine Datei, kein Server).
    /// Jedes Speichern ist eine Transaktion: Entweder steht der neue Stand ganz in der Datei oder der alte bleibt.
    /// Verbindungen bestehen nur während des Zugriffs, damit OneDrive und Sicherungen die Datei nicht gesperrt finden.
    /// </summary>
    public sealed class SqliteStorage : IDataStorage
    {
        public const int SchemaVersion = 1;
        public static readonly SqliteStorage Instance = new SqliteStorage();

        /// <summary>Speicherort der Datenbank, bewusst außerhalb von OneDrive.</summary>
        public const string DefaultFolder = @"C:\Daten";
        public const string DefaultPath = DefaultFolder + @"\Kostenstellen PlanIst.db";

        public static bool IsDatabaseFile(string path)
        {
            var e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".db" || e == ".sqlite" || e == ".sqlite3";
        }

        /// <summary>
        /// Öffnet den Datenbestand. Ohne Angabe: Standard-Datenbank; gibt es sie noch nicht, wird sie angelegt
        /// und eine vorhandene Textdatei der Vorversion übernommen (die Textdatei bleibt unverändert liegen).
        /// Ein Pfad mit .txt öffnet weiterhin die Textdatei.
        /// </summary>
        public static DataStore Open(string path)
        {
            if (path != null && !IsDatabaseFile(path)) return DataStore.Load(path);
            return path == null ? Open(DefaultPath, DataStore.DefaultPath) : Open(path, null);
        }

        /// <summary>Datenbank öffnen; fehlt sie, mit dem Inhalt der früheren Textdatei (falls vorhanden) anlegen.</summary>
        public static DataStore Open(string path, string legacy)
        {
            path = Path.GetFullPath(path);
            if (!File.Exists(path))
            {
                bool take = legacy != null && File.Exists(legacy);
                Create(path, take ? DataStore.Load(legacy) : new DataStore());
                if (legacy != null) TakeSettings(new Settings(legacy).FilePath, new Settings(path).FilePath);
            }
            return DataStore.Load(path, Instance);
        }

        /// <summary>Fenster- und Ansichtseinstellungen der Vorversion mitnehmen; ohne sie gelten die Vorgaben.</summary>
        private static void TakeSettings(string from, string to)
        {
            try { if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Neue Datenbank erst vollständig unter anderem Namen schreiben, dann umbenennen.</summary>
        private static void Create(string path, DataStore content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + ".neu";
            File.Delete(tmp);
            File.Delete(tmp + "-journal");
            Instance.Save(content, tmp);
            File.Move(tmp, path);
        }

        private static SqliteConnection Connect(string path, SqliteOpenMode mode)
        {
            var c = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = mode,
                Pooling = false,
                DefaultTimeout = 5,
                // Alte Textdateien dürfen Werte zu unbekannten Kostenstellen enthalten; sie sollen erhalten bleiben
                ForeignKeys = false
            }.ToString());
            try { c.Open(); return c; }
            catch { c.Dispose(); throw; }
        }

        private static long Scalar(SqliteConnection c, string sql)
        {
            using var q = c.CreateCommand();
            q.CommandText = sql;
            return Convert.ToInt64(q.ExecuteScalar());
        }

        private static void Exec(SqliteConnection c, SqliteTransaction t, string sql)
        {
            using var q = c.CreateCommand();
            q.Transaction = t;
            q.CommandText = sql;
            q.ExecuteNonQuery();
        }

        private static void CheckVersion(SqliteConnection c)
        {
            long v = Scalar(c, "PRAGMA user_version");
            if (v > SchemaVersion)
                throw new InvalidDataException("Die Datenbank stammt aus einer neueren Version der App. Bitte die App aktualisieren.");
            if (v == 0 && Scalar(c, "SELECT count(*) FROM sqlite_master") > 0)
                throw new InvalidDataException("Diese SQLite-Datenbank gehört nicht zu Kostenstellen PlanIst.");
        }

        public void Load(DataStore ds, string path)
        {
            using var c = Connect(path, SqliteOpenMode.ReadWrite);
            CheckVersion(c);
            if (Scalar(c, "PRAGMA user_version") == 0) return; // leere Datei
            void Read(string sql, Action<SqliteDataReader> row)
            {
                using var q = c.CreateCommand();
                q.CommandText = sql;
                using var r = q.ExecuteReader();
                while (r.Read()) row(r);
            }
            static double? D(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
            static string S(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);

            Read("SELECT name FROM gruppen ORDER BY reihenfolge, name", r => ds.Groups.Add(r.GetString(0)));
            Read("SELECT nr, name, gruppe FROM kostenstellen", r =>
            {
                var g = S(r, 2);
                ds.CostCenters.Add(new CostCenter { Nr = r.GetString(0), Name = S(r, 1), Group = g });
                if (g != "" && !ds.Groups.Contains(g)) ds.Groups.Add(g);
            });
            Read("SELECT kostenstelle, jahr, monat, plan, ist FROM werte", r =>
            {
                var v = new MonthValue { Plan = D(r, 3), Ist = D(r, 4) };
                if (!v.IsEmpty) ds.Values[(r.GetString(0), r.GetInt32(1), r.GetInt32(2))] = v;
            });
            Read("SELECT objekt, jahr, monat, text, dx, dy FROM kommentare ORDER BY id", r =>
                ds.Comments.Add(new Comment
                {
                    Object = r.GetString(0), Year = r.GetInt32(1), Month = r.GetInt32(2), Text = r.GetString(3),
                    Dx = (float)r.GetDouble(4), Dy = (float)r.GetDouble(5)
                }));
            Read("SELECT zeile FROM sonstige_zeilen ORDER BY id", r => ds.UnknownLines.Add(r.GetString(0)));
        }

        public void Save(DataStore ds, string path)
        {
            using var c = Connect(path, SqliteOpenMode.ReadWriteCreate);
            CheckVersion(c);
            using var t = c.BeginTransaction();
            Exec(c, t, Schema);

            void Write(string sql, Action<Action<object[]>> rows)
            {
                using var q = c.CreateCommand();
                q.Transaction = t;
                q.CommandText = sql;
                rows(values =>
                {
                    q.Parameters.Clear();
                    for (int i = 0; i < values.Length; i++) q.Parameters.AddWithValue("$" + (i + 1), values[i] ?? DBNull.Value);
                    q.ExecuteNonQuery();
                });
            }

            Write("INSERT INTO gruppen(name, reihenfolge) VALUES($1, $2)", add =>
            {
                for (int i = 0; i < ds.Groups.Count; i++) add(new object[] { ds.Groups[i], i + 1 });
            });
            Write("INSERT INTO kostenstellen(nr, name, gruppe) VALUES($1, $2, $3)", add =>
            {
                foreach (var k in ds.CostCenters) add(new object[] { k.Nr, k.Name ?? "", string.IsNullOrEmpty(k.Group) ? null : k.Group });
            });
            Write("INSERT INTO werte(kostenstelle, jahr, monat, plan, ist) VALUES($1, $2, $3, $4, $5)", add =>
            {
                foreach (var kv in ds.Values.Where(kv => !kv.Value.IsEmpty))
                    add(new object[] { kv.Key.nr, kv.Key.year, kv.Key.month, kv.Value.Plan, kv.Value.Ist });
            });
            Write("INSERT INTO kommentare(objekt, jahr, monat, text, dx, dy) VALUES($1, $2, $3, $4, $5, $6)", add =>
            {
                foreach (var k in ds.Comments)
                    add(new object[] { k.Object, k.Year, k.Month, k.Text, Math.Round(k.Dx, 1), Math.Round(k.Dy, 1) });
            });
            Write("INSERT INTO sonstige_zeilen(zeile) VALUES($1)", add =>
            {
                foreach (var u in ds.UnknownLines) add(new object[] { u });
            });
            t.Commit();
        }

        /// <summary>Tabellen bei Bedarf anlegen und für den neuen Stand leeren (innerhalb der Transaktion).</summary>
        private const string Schema = @"
CREATE TABLE IF NOT EXISTS gruppen (
    name        TEXT PRIMARY KEY NOT NULL,
    reihenfolge INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS kostenstellen (
    nr     TEXT PRIMARY KEY NOT NULL,
    name   TEXT NOT NULL DEFAULT '',
    gruppe TEXT REFERENCES gruppen(name)      -- NULL = ohne Gruppe
);
CREATE TABLE IF NOT EXISTS werte (
    kostenstelle TEXT NOT NULL REFERENCES kostenstellen(nr),
    jahr         INTEGER NOT NULL,
    monat        INTEGER NOT NULL CHECK (monat BETWEEN 1 AND 12),
    plan         REAL,                        -- EUR, NULL = nicht erfasst
    ist          REAL,
    PRIMARY KEY (kostenstelle, jahr, monat)
);
CREATE TABLE IF NOT EXISTS kommentare (
    id     INTEGER PRIMARY KEY,
    objekt TEXT NOT NULL,                     -- * | G:Gruppe | U | K:Nr
    jahr   INTEGER NOT NULL,
    monat  INTEGER NOT NULL,                  -- 0 = kumulierter Vergleich
    text   TEXT NOT NULL,
    dx     REAL NOT NULL DEFAULT 0,
    dy     REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS sonstige_zeilen (  -- nicht lesbare Zeilen aus der früheren Textdatei
    id    INTEGER PRIMARY KEY,
    zeile TEXT NOT NULL
);
CREATE VIEW IF NOT EXISTS plan_ist AS
    SELECT k.gruppe, w.kostenstelle, k.name, w.jahr, w.monat, w.plan, w.ist,
           CASE WHEN w.ist IS NOT NULL THEN round(w.ist - coalesce(w.plan, 0), 2) END AS abweichung
    FROM werte w LEFT JOIN kostenstellen k ON k.nr = w.kostenstelle;
DELETE FROM werte;
DELETE FROM kostenstellen;
DELETE FROM gruppen;
DELETE FROM kommentare;
DELETE FROM sonstige_zeilen;
PRAGMA user_version = 1;
";
    }
}
