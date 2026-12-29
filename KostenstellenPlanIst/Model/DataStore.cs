using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PlanIst.Model
{
    /// <summary>Eine Kostenstelle.</summary>
    public sealed class CostCenter
    {
        public string Nr;
        public string Name;
        public string Group; // leer = ohne Gruppe

        public string Display => string.IsNullOrEmpty(Name) ? Nr : Nr + "  " + Name;
    }

    /// <summary>Plan- und Istwert eines Monats.</summary>
    public struct MonthValue
    {
        public double? Plan;
        public double? Ist;
        public bool IsEmpty => Plan == null && Ist == null;
    }

    /// <summary>Kommentar zu einem Datenpunkt.</summary>
    public sealed class Comment
    {
        public string Object;  // "*", "G:Gruppe", "U", "K:Nr"
        public int Year;
        public int Month;      // 0 = kumulierter Vergleich
        public string Text;
        public float Dx, Dy;   // Versatz der Marke in logischen Pixeln
        public bool HasOffset => Math.Abs(Dx) > 0.01f || Math.Abs(Dy) > 0.01f;
    }

    /// <summary>Anderes Speicherformat als die Textdatei (Desktop-App: SQLite). Fehler als Ausnahme melden.</summary>
    public interface IDataStorage
    {
        void Load(DataStore ds, string path);
        void Save(DataStore ds, string path);
    }

    /// <summary>
    /// Datenbestand im Speicher, ohne IDataStorage als Textdatei (UTF-8, tabulatorgetrennt) abgelegt.
    /// Jede Änderung wird sofort gespeichert.
    /// </summary>
    public sealed class DataStore
    {
        public string FilePath { get; private set; }
        public readonly List<string> Groups = new List<string>();
        public readonly List<CostCenter> CostCenters = new List<CostCenter>();
        public readonly Dictionary<(string nr, int year, int month), MonthValue> Values = new Dictionary<(string, int, int), MonthValue>();
        public readonly List<Comment> Comments = new List<Comment>();
        /// <summary>Nicht lesbare Zeilen der Textdatei, werden unverändert mitgeführt.</summary>
        public readonly List<string> UnknownLines = new List<string>();
        private IDataStorage storage;

        /// <summary>Wird nach jeder Änderung ausgelöst.</summary>
        public event Action Changed;
        /// <summary>Speichern abschalten (z. B. für Tests oder Sammeländerungen).</summary>
        public bool AutoSave = true;
        public string LastSaveError { get; private set; }
        private int batchDepth;
        private bool batchDirty;

        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Kostenstellen PlanIst");
        public static string DefaultPath => Path.Combine(DefaultFolder, "Kostenstellen PlanIst-daten.txt");

        public static DataStore Load(string path)
        {
            var ds = new DataStore { FilePath = Path.GetFullPath(path) };
            if (File.Exists(ds.FilePath))
            {
                foreach (var raw in File.ReadAllLines(ds.FilePath, Encoding.UTF8))
                    ds.ParseLine(raw);
            }
            ds.Normalize();
            return ds;
        }

        public static DataStore Load(string path, IDataStorage storage)
        {
            var ds = new DataStore { FilePath = Path.GetFullPath(path), storage = storage };
            storage.Load(ds, ds.FilePath);
            ds.Normalize();
            return ds;
        }

        private void ParseLine(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            var line = raw.TrimEnd('\r', '\n');
            var p = line.Split('\t');
            try
            {
                switch (p[0])
                {
                    case "GRP":
                        if (p.Length > 1 && p[1].Trim() != "" && !Groups.Contains(p[1].Trim())) Groups.Add(p[1].Trim());
                        return;
                    case "KST":
                        if (p.Length > 1 && p[1].Trim() != "")
                        {
                            var nr = p[1].Trim();
                            if (FindCostCenter(nr) != null) return;
                            var grp = p.Length > 3 ? p[3].Trim() : "";
                            CostCenters.Add(new CostCenter { Nr = nr, Name = p.Length > 2 ? p[2].Trim() : "", Group = grp });
                            if (grp != "" && !Groups.Contains(grp)) Groups.Add(grp);
                        }
                        return;
                    case "VAL":
                        if (p.Length >= 4)
                        {
                            var nr = p[1].Trim();
                            int y = int.Parse(p[2], Inv), m = int.Parse(p[3], Inv);
                            if (m < 1 || m > 12) return;
                            var v = new MonthValue
                            {
                                Plan = p.Length > 4 ? ParseInv(p[4]) : null,
                                Ist = p.Length > 5 ? ParseInv(p[5]) : null
                            };
                            if (!v.IsEmpty) Values[(nr, y, m)] = v;
                        }
                        return;
                    case "CMT":
                        if (p.Length >= 5)
                        {
                            var c = new Comment
                            {
                                Object = p[1].Trim(),
                                Year = int.Parse(p[2], Inv),
                                Month = int.Parse(p[3], Inv),
                                Text = Unescape(p[4])
                            };
                            if (p.Length >= 7)
                            {
                                c.Dx = (float)(ParseInv(p[5]) ?? 0);
                                c.Dy = (float)(ParseInv(p[6]) ?? 0);
                            }
                            if (!string.IsNullOrWhiteSpace(c.Text)) Comments.Add(c);
                        }
                        return;
                }
            }
            catch
            {
                // fehlerhafte Zeile unten unverändert wieder ausgeben
            }
            UnknownLines.Add(line);
        }

        private static double? ParseInv(string s)
        {
            s = s?.Trim();
            if (string.IsNullOrEmpty(s)) return null;
            return double.Parse(s, NumberStyles.Float, Inv);
        }

        public static string Escape(string s) =>
            (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\\n");

        public static string Unescape(string s)
        {
            if (s == null || s.IndexOf('\\') < 0) return s ?? "";
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static string F(double? v) => v.HasValue ? v.Value.ToString("R", Inv) : "";

        private void Normalize()
        {
            CostCenters.Sort((a, b) => CompareNr(a.Nr, b.Nr));
        }

        /// <summary>Sortierung nach Nummer: numerisch, wenn beide Zahlen sind, sonst Text.</summary>
        public static int CompareNr(string a, string b)
        {
            bool na = long.TryParse(a, NumberStyles.Integer, Inv, out var la);
            bool nb = long.TryParse(b, NumberStyles.Integer, Inv, out var lb);
            if (na && nb) return la.CompareTo(lb);
            if (na != nb) return na ? -1 : 1;
            return string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
        }

        // ------------------------------------------------------------ Speichern

        public void BeginBatch() { batchDepth++; }
        public void EndBatch()
        {
            if (--batchDepth == 0 && batchDirty) { batchDirty = false; Commit(); }
        }

        /// <summary>Nach jeder Änderung: sortieren, speichern, benachrichtigen.</summary>
        public void Commit()
        {
            if (batchDepth > 0) { batchDirty = true; return; }
            Normalize();
            if (AutoSave) Save();
            Changed?.Invoke();
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                if (storage != null)
                {
                    storage.Save(this, FilePath);
                    LastSaveError = null;
                    return true;
                }
                var sb = new StringBuilder();
                foreach (var g in Groups) sb.Append("GRP\t").Append(g).Append('\n');
                foreach (var k in CostCenters)
                    sb.Append("KST\t").Append(k.Nr).Append('\t').Append(k.Name ?? "").Append('\t').Append(k.Group ?? "").Append('\n');
                var order = CostCenters.Select((k, i) => (k.Nr, i)).ToDictionary(x => x.Nr, x => x.i);
                foreach (var kv in Values
                    .Where(kv => !kv.Value.IsEmpty)
                    .OrderBy(kv => order.TryGetValue(kv.Key.nr, out var i) ? i : int.MaxValue)
                    .ThenBy(kv => kv.Key.nr, StringComparer.Ordinal)
                    .ThenBy(kv => kv.Key.year).ThenBy(kv => kv.Key.month))
                {
                    sb.Append("VAL\t").Append(kv.Key.nr).Append('\t').Append(kv.Key.year.ToString(Inv)).Append('\t')
                      .Append(kv.Key.month.ToString(Inv)).Append('\t').Append(F(kv.Value.Plan)).Append('\t').Append(F(kv.Value.Ist)).Append('\n');
                }
                foreach (var c in Comments.OrderBy(c => c.Year).ThenBy(c => c.Object, StringComparer.Ordinal).ThenBy(c => c.Month))
                {
                    sb.Append("CMT\t").Append(c.Object).Append('\t').Append(c.Year.ToString(Inv)).Append('\t')
                      .Append(c.Month.ToString(Inv)).Append('\t').Append(Escape(c.Text));
                    if (c.HasOffset)
                        sb.Append('\t').Append(Math.Round(c.Dx, 1).ToString("R", Inv)).Append('\t').Append(Math.Round(c.Dy, 1).ToString("R", Inv));
                    sb.Append('\n');
                }
                foreach (var u in UnknownLines) sb.Append(u).Append('\n');

                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                ReplaceWithRetry(tmp, FilePath);
                LastSaveError = null;
                return true;
            }
            catch (Exception ex)
            {
                LastSaveError = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Ersetzt die Datei atomar. Synchronisierte Ordner (z. B. OneDrive) sperren die Datei manchmal kurz:
        /// dann erneut versuchen und zuletzt die Datei direkt überschreiben.
        /// </summary>
        private static void ReplaceWithRetry(string tmp, string target)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(target)) File.Replace(tmp, target, null, true);
                    else File.Move(tmp, target);
                    return;
                }
                catch (IOException) when (attempt < 4) { System.Threading.Thread.Sleep(120 * (attempt + 1)); }
                catch (UnauthorizedAccessException) when (attempt < 4) { System.Threading.Thread.Sleep(120 * (attempt + 1)); }
                catch (Exception) when (attempt >= 4 && File.Exists(tmp))
                {
                    File.Copy(tmp, target, true);
                    File.Delete(tmp);
                    return;
                }
            }
        }

        // ------------------------------------------------------------ Kostenstellen & Gruppen

        public CostCenter FindCostCenter(string nr) => CostCenters.FirstOrDefault(k => k.Nr == nr);

        public IEnumerable<CostCenter> InGroup(string g) => CostCenters.Where(k => (k.Group ?? "") == (g ?? ""));

        public void AddCostCenter(string nr, string name, string group)
        {
            if (!string.IsNullOrEmpty(group) && !Groups.Contains(group)) Groups.Add(group);
            CostCenters.Add(new CostCenter { Nr = nr, Name = name ?? "", Group = group ?? "" });
            Commit();
        }

        public void UpdateCostCenter(CostCenter k, string newNr, string name, string group)
        {
            if (!string.IsNullOrEmpty(group) && !Groups.Contains(group)) Groups.Add(group);
            if (newNr != k.Nr)
            {
                foreach (var key in Values.Keys.Where(x => x.nr == k.Nr).ToList())
                {
                    var v = Values[key];
                    Values.Remove(key);
                    Values[(newNr, key.year, key.month)] = v;
                }
                foreach (var c in Comments.Where(c => c.Object == "K:" + k.Nr)) c.Object = "K:" + newNr;
                k.Nr = newNr;
            }
            k.Name = name ?? "";
            k.Group = group ?? "";
            Commit();
        }

        public void DeleteCostCenter(CostCenter k)
        {
            CostCenters.Remove(k);
            foreach (var key in Values.Keys.Where(x => x.nr == k.Nr).ToList()) Values.Remove(key);
            Comments.RemoveAll(c => c.Object == "K:" + k.Nr);
            Commit();
        }

        public void AddGroup(string g)
        {
            if (string.IsNullOrWhiteSpace(g) || Groups.Contains(g)) return;
            Groups.Add(g);
            Commit();
        }

        public void RenameGroup(string oldName, string newName)
        {
            int i = Groups.IndexOf(oldName);
            if (i < 0 || string.IsNullOrWhiteSpace(newName)) return;
            if (Groups.Contains(newName) && newName != oldName)
            {
                // zusammenführen
                Groups.RemoveAt(i);
            }
            else Groups[i] = newName;
            foreach (var k in CostCenters.Where(k => k.Group == oldName)) k.Group = newName;
            foreach (var c in Comments.Where(c => c.Object == "G:" + oldName)) c.Object = "G:" + newName;
            Commit();
        }

        /// <summary>Gruppe löschen: Kostenstellen bleiben erhalten und haben danach keine Gruppe.</summary>
        public void DeleteGroup(string g)
        {
            Groups.Remove(g);
            foreach (var k in CostCenters.Where(k => k.Group == g)) k.Group = "";
            Comments.RemoveAll(c => c.Object == "G:" + g);
            Commit();
        }

        public void MoveGroup(string g, int delta)
        {
            int i = Groups.IndexOf(g), j = i + delta;
            if (i < 0 || j < 0 || j >= Groups.Count) return;
            Groups.RemoveAt(i);
            Groups.Insert(j, g);
            Commit();
        }

        public void AssignGroup(CostCenter k, string g)
        {
            k.Group = g ?? "";
            if (!string.IsNullOrEmpty(g) && !Groups.Contains(g)) Groups.Add(g);
            Commit();
        }

        public bool HasUngrouped => CostCenters.Any(k => string.IsNullOrEmpty(k.Group));

        // ------------------------------------------------------------ Werte

        public MonthValue Get(string nr, int year, int month) =>
            Values.TryGetValue((nr, year, month), out var v) ? v : default;

        public void SetPlan(string nr, int year, int month, double? plan, bool commit = true)
        {
            var v = Get(nr, year, month);
            v.Plan = plan;
            Put(nr, year, month, v);
            if (commit) Commit();
        }

        public void SetIst(string nr, int year, int month, double? ist, bool commit = true)
        {
            var v = Get(nr, year, month);
            v.Ist = ist;
            Put(nr, year, month, v);
            if (commit) Commit();
        }

        private void Put(string nr, int year, int month, MonthValue v)
        {
            if (v.IsEmpty) Values.Remove((nr, year, month));
            else Values[(nr, year, month)] = v;
        }

        public IEnumerable<int> Years()
        {
            var set = new SortedSet<int>(Values.Keys.Select(k => k.year));
            foreach (var c in Comments) set.Add(c.Year);
            return set;
        }

        // ------------------------------------------------------------ Kommentare

        public Comment FindComment(string obj, int year, int month) =>
            Comments.FirstOrDefault(c => c.Object == obj && c.Year == year && c.Month == month);

        public void SetComment(string obj, int year, int month, string text)
        {
            var c = FindComment(obj, year, month);
            if (string.IsNullOrWhiteSpace(text))
            {
                if (c != null) Comments.Remove(c);
            }
            else if (c == null) Comments.Add(new Comment { Object = obj, Year = year, Month = month, Text = text.Trim() });
            else c.Text = text.Trim();
            Commit();
        }

        public void DeleteComment(Comment c)
        {
            Comments.Remove(c);
            Commit();
        }

        public void SetCommentOffset(Comment c, float dx, float dy)
        {
            c.Dx = dx; c.Dy = dy;
            Commit();
        }
    }
}
