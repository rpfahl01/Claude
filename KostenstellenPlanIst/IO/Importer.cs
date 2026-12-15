using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PlanIst.Model;

namespace PlanIst.IO
{
    public sealed class ImportRow
    {
        public int Line;
        public string Nr;
        public int Year, Month;
        public double Value;
    }

    public sealed class ImportGroup
    {
        public string Nr;
        public int Year, Month;
        public double Sum;
        public readonly List<int> Lines = new List<int>();
        public bool Merged => Lines.Count > 1;
    }

    public sealed class ImportResult
    {
        public string Source;
        public readonly List<ImportRow> Rows = new List<ImportRow>();
        public readonly List<(int Line, string Message)> Errors = new List<(int, string)>();
        public readonly List<ImportGroup> Groups = new List<ImportGroup>();
        public readonly SortedSet<string> UnknownNrs = new SortedSet<string>(Comparer<string>.Create(DataStore.CompareNr));
        public bool HeaderSkipped;
        public int MergedRows => Groups.Where(g => g.Merged).Sum(g => g.Lines.Count);
        public int MergedGroups => Groups.Count(g => g.Merged);
    }

    public sealed class ImportApplyResult
    {
        public int Written, Created, SkippedUnknown, Overwritten;
    }

    /// <summary>
    /// Import von Ist-Werten aus .xlsx/.xlsm/.csv. Spalten: A Kostenstelle, B Monat, C Jahr, D Wert.
    /// Doppelte Kombinationen werden addiert.
    /// </summary>
    public static class Importer
    {
        public static ImportResult Parse(string path, DataStore ds)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            List<List<Cell>> table;
            if (ext == ".xlsx" || ext == ".xlsm") table = XlsxReader.ReadFirstSheet(path);
            else if (ext == ".csv" || ext == ".txt") table = ReadCsv(path);
            else throw new InvalidDataException("Nicht unterstütztes Dateiformat: " + ext + " (erwartet .xlsx, .xlsm oder .csv)");
            var res = Analyze(table, ds);
            res.Source = path;
            return res;
        }

        public static ImportResult Analyze(List<List<Cell>> table, DataStore ds)
        {
            var res = new ImportResult();
            bool firstContent = true;
            for (int i = 0; i < table.Count; i++)
            {
                int line = i + 1;
                var row = table[i];
                Cell C(int c) => c < row.Count ? row[c] : new Cell();
                if (row.Count == 0 || row.Take(4).All(c => c.IsEmpty)) continue;
                bool isFirst = firstContent;
                firstContent = false;

                var a = C(0); var b = C(1); var cy = C(2); var d = C(3);
                // Kopfzeile erkennen
                if (isFirst && !d.Number.HasValue && !Fmt.TryParseNumber(d.Text, out _))
                {
                    res.HeaderSkipped = true;
                    continue;
                }
                var errs = new List<string>();
                string nr = CellToKey(a);
                if (string.IsNullOrEmpty(nr)) errs.Add("Kostenstelle fehlt");

                int? year = ParseYear(cy);
                int? month = ParseMonth(b, ref year);
                if (month == null) errs.Add(b.IsEmpty ? "Monat fehlt" : $"Monat „{b}“ ungültig");
                if (year == null) errs.Add(cy.IsEmpty ? "Jahr fehlt" : $"Jahr „{cy}“ ungültig");

                double val = 0;
                if (d.Number.HasValue) val = d.Number.Value;
                else if (d.IsEmpty) errs.Add("Wert fehlt");
                else if (!Fmt.TryParseNumber(d.Text, out val)) errs.Add($"Wert „{d.Text}“ ist keine Zahl");

                if (errs.Count > 0) { res.Errors.Add((line, string.Join("; ", errs))); continue; }
                res.Rows.Add(new ImportRow { Line = line, Nr = nr, Year = year.Value, Month = month.Value, Value = val });
                if (ds != null && ds.FindCostCenter(nr) == null) res.UnknownNrs.Add(nr);
            }
            var map = new Dictionary<(string, int, int), ImportGroup>();
            foreach (var r in res.Rows)
            {
                var key = (r.Nr, r.Year, r.Month);
                if (!map.TryGetValue(key, out var g))
                {
                    g = new ImportGroup { Nr = r.Nr, Year = r.Year, Month = r.Month };
                    map[key] = g;
                    res.Groups.Add(g);
                }
                g.Sum += r.Value;
                g.Lines.Add(r.Line);
            }
            foreach (var g in res.Groups) g.Sum = Math.Round(g.Sum, 6);
            return res;
        }

        /// <summary>Übernimmt die Ist-Werte (ersetzt vorhandene Ist-Werte derselben Monate).</summary>
        public static ImportApplyResult Apply(DataStore ds, ImportResult res, bool createUnknown)
        {
            var ar = new ImportApplyResult();
            ds.BeginBatch();
            try
            {
                if (createUnknown)
                    foreach (var nr in res.UnknownNrs)
                        if (ds.FindCostCenter(nr) == null)
                        {
                            ds.CostCenters.Add(new CostCenter { Nr = nr, Name = "", Group = "" });
                            ar.Created++;
                        }
                foreach (var g in res.Groups)
                {
                    if (ds.FindCostCenter(g.Nr) == null) { ar.SkippedUnknown += g.Lines.Count; continue; }
                    if (ds.Get(g.Nr, g.Year, g.Month).Ist.HasValue) ar.Overwritten++;
                    ds.SetIst(g.Nr, g.Year, g.Month, g.Sum, commit: false);
                    ar.Written++;
                }
                ds.Commit();
            }
            finally { ds.EndBatch(); }
            return ar;
        }

        public static string Report(ImportResult res, ImportApplyResult ar, bool createUnknown)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Import Ist-Werte: " + res.Source);
            sb.AppendLine("Zeitpunkt: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", Fmt.De));
            sb.AppendLine();
            sb.AppendLine($"Gültige Zeilen:          {res.Rows.Count}");
            sb.AppendLine($"Werte (KST/Jahr/Monat):  {res.Groups.Count}");
            sb.AppendLine($"Addierte Zeilen:         {res.MergedRows} (in {res.MergedGroups} Kombination{(res.MergedGroups == 1 ? "" : "en")})");
            sb.AppendLine($"Fehlerhafte Zeilen:      {res.Errors.Count}");
            sb.AppendLine($"Unbekannte Kostenstellen:{(res.UnknownNrs.Count == 0 ? " keine" : " " + string.Join(", ", res.UnknownNrs))}");
            if (ar != null)
            {
                sb.AppendLine();
                sb.AppendLine($"Übernommen:              {ar.Written} Werte ({ar.Overwritten} ersetzt)");
                sb.AppendLine($"Neu angelegt:            {ar.Created} Kostenstellen");
                if (ar.SkippedUnknown > 0) sb.AppendLine($"Übersprungen:            {ar.SkippedUnknown} Zeilen mit unbekannter Kostenstelle" + (createUnknown ? "" : " (anlegen mit --create)"));
            }
            if (res.MergedGroups > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Addierte Zeilen:");
                foreach (var g in res.Groups.Where(g => g.Merged))
                    sb.AppendLine($"  KST {g.Nr} {Fmt.MonthShort[g.Month]} {g.Year}: Zeilen {string.Join(", ", g.Lines)} → {Fmt.Euro(g.Sum)}");
            }
            if (res.Errors.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Fehler:");
                foreach (var e in res.Errors) sb.AppendLine($"  Zeile {e.Line}: {e.Message}");
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ Hilfen

        private static string CellToKey(Cell c)
        {
            if (c.Number.HasValue)
            {
                var d = c.Number.Value;
                return Math.Abs(d - Math.Round(d)) < 1e-9 ? ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture) : d.ToString(CultureInfo.InvariantCulture);
            }
            return (c.Text ?? "").Trim();
        }

        private static int? ParseYear(Cell c)
        {
            if (c.Number.HasValue)
            {
                if (c.IsDate) return SafeDate(c.Number.Value)?.Year;
                var d = c.Number.Value;
                if (d == Math.Floor(d) && d >= 1900 && d <= 2200) return (int)d;
                return null;
            }
            var s = (c.Text ?? "").Trim();
            if (s == "") return null;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) && y >= 1900 && y <= 2200) return y;
            return null;
        }

        private static readonly string[][] MonthNames =
        {
            null,
            new[]{"jan","januar","jän","jänner","january"},
            new[]{"feb","februar","february"},
            new[]{"mär","mrz","maer","märz","maerz","mar","march"},
            new[]{"apr","april"},
            new[]{"mai","may"},
            new[]{"jun","juni","june"},
            new[]{"jul","juli","july"},
            new[]{"aug","august"},
            new[]{"sep","sept","september"},
            new[]{"okt","oktober","oct","october"},
            new[]{"nov","november"},
            new[]{"dez","dezember","dec","december"},
        };

        private static int? ParseMonth(Cell c, ref int? year)
        {
            if (c.Number.HasValue)
            {
                var d = c.Number.Value;
                if (!c.IsDate && d == Math.Floor(d) && d >= 1 && d <= 12) return (int)d;
                if (c.IsDate || d > 365)
                {
                    var dt = SafeDate(d);
                    if (dt == null) return null;
                    year ??= dt.Value.Year;
                    return dt.Value.Month;
                }
                return null;
            }
            var s = (c.Text ?? "").Trim().TrimEnd('.').ToLowerInvariant();
            if (s == "") return null;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)) return m >= 1 && m <= 12 ? m : (int?)null;
            for (int i = 1; i <= 12; i++) if (MonthNames[i].Contains(s)) return i;
            // Formen wie 03.2026, 3/2026, 2026-03, 01.03.2026
            var parts = s.Split(new[] { '.', '/', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var p0) && int.TryParse(parts[1], out var p1))
            {
                if (p0 >= 1 && p0 <= 12 && p1 >= 1900) { year ??= p1; return p0; }
                if (p1 >= 1 && p1 <= 12 && p0 >= 1900) { year ??= p0; return p1; }
            }
            if (DateTime.TryParse(s, Fmt.De, DateTimeStyles.None, out var dt2)) { year ??= dt2.Year; return dt2.Month; }
            return null;
        }

        private static DateTime? SafeDate(double oa)
        {
            try { return DateTime.FromOADate(oa); } catch { return null; }
        }

        public static List<List<Cell>> ReadCsv(string path)
        {
            byte[] bytes;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var ms = new MemoryStream()) { fs.CopyTo(ms); bytes = ms.ToArray(); }
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            var firstLine = text.Split('\n').FirstOrDefault() ?? "";
            char delim = firstLine.Count(ch => ch == ';') > 0 ? ';' : firstLine.Contains('\t') ? '\t' : ',';
            var rows = new List<List<Cell>>();
            var cur = new List<Cell>();
            var field = new StringBuilder();
            bool inQ = false, wasQuoted = false;
            void EndField()
            {
                var s = field.ToString();
                if (!wasQuoted) s = s.Trim();
                cur.Add(new Cell { Text = s });
                field.Clear(); wasQuoted = false;
            }
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (inQ)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQ = false;
                    }
                    else field.Append(ch);
                    continue;
                }
                if (ch == '"' && field.ToString().Trim().Length == 0) { inQ = true; wasQuoted = true; field.Clear(); }
                else if (ch == delim) EndField();
                else if (ch == '\r') { }
                else if (ch == '\n') { EndField(); rows.Add(cur); cur = new List<Cell>(); }
                else field.Append(ch);
            }
            if (field.Length > 0 || cur.Count > 0) { EndField(); rows.Add(cur); }
            // Zahlen in Spalten erkennen bleibt Analyze überlassen (Text wird robust geparst),
            // aber reine Ganzzahlen für Monat/Jahr ebenfalls als Text belassen.
            return rows;
        }
    }
}
