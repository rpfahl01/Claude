using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PlanIst.IO
{
    /// <summary>Zelle aus einer Tabelle: Text oder Zahl.</summary>
    public sealed class Cell
    {
        public string Text;
        public double? Number;
        public bool IsDate;
        public override string ToString() => Number.HasValue ? Number.Value.ToString(CultureInfo.InvariantCulture) : Text ?? "";
        public bool IsEmpty => !Number.HasValue && string.IsNullOrWhiteSpace(Text);
    }

    /// <summary>Liest das erste Tabellenblatt einer .xlsx/.xlsm-Datei (ZIP + XML, ohne Zusatzpakete).</summary>
    public static class XlsxReader
    {
        private const string NsMain = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        public static List<List<Cell>> ReadFirstSheet(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var shared = ReadSharedStrings(zip);
            var dateStyles = ReadDateStyles(zip);
            var sheetPath = FindFirstSheet(zip);
            var entry = GetEntry(zip, sheetPath) ?? throw new InvalidDataException("Kein Tabellenblatt gefunden.");
            var rows = new SortedDictionary<int, SortedDictionary<int, Cell>>();
            using (var s = entry.Open())
            using (var r = XmlReader.Create(s, new XmlReaderSettings { IgnoreWhitespace = false, DtdProcessing = DtdProcessing.Prohibit }))
            {
                int autoRow = 0;
                r.MoveToContent();
                while (!r.EOF)
                {
                    if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                    if (r.LocalName == "row")
                    {
                        var rr = r.GetAttribute("r");
                        autoRow = rr != null ? int.Parse(rr, CultureInfo.InvariantCulture) : autoRow + 1;
                        r.Read();
                        continue;
                    }
                    if (r.LocalName != "c") { r.Read(); continue; }
                    var el = (XElement)XNode.ReadFrom(r); // liest die ganze Zelle und rückt weiter
                    string refAttr = (string)el.Attribute("r"), t = (string)el.Attribute("t"), sAttr = (string)el.Attribute("s");
                    int row = autoRow, col;
                    if (refAttr != null) ParseRef(refAttr, out row, out col);
                    else col = rows.TryGetValue(row, out var ex) && ex.Count > 0 ? ex.Keys.Max() + 1 : 0;
                    string v = el.Elements().FirstOrDefault(x => x.Name.LocalName == "v")?.Value;
                    var isEl = el.Elements().FirstOrDefault(x => x.Name.LocalName == "is");
                    string inl = isEl == null ? null : RichText(isEl);
                    var cell = new Cell();
                    switch (t)
                    {
                        case "s":
                            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var si) && si >= 0 && si < shared.Count) cell.Text = shared[si];
                            break;
                        case "inlineStr": cell.Text = inl; break;
                        case "str": cell.Text = v; break;
                        case "b": cell.Number = v == "1" ? 1 : 0; break;
                        case "e": cell.Text = v; break;
                        default:
                            if (v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                            {
                                cell.Number = d;
                                if (sAttr != null && int.TryParse(sAttr, out var styleIdx) && dateStyles.Contains(styleIdx)) cell.IsDate = true;
                            }
                            else cell.Text = v;
                            break;
                    }
                    if (!rows.TryGetValue(row, out var cols)) rows[row] = cols = new SortedDictionary<int, Cell>();
                    cols[col] = cell;
                }
            }
            var result = new List<List<Cell>>();
            if (rows.Count == 0) return result;
            int maxRow = rows.Keys.Max();
            for (int i = 1; i <= maxRow; i++)
            {
                var list = new List<Cell>();
                if (rows.TryGetValue(i, out var cols))
                {
                    int maxCol = cols.Keys.Max();
                    for (int c = 0; c <= maxCol; c++) list.Add(cols.TryGetValue(c, out var cell) ? cell : new Cell());
                }
                result.Add(list);
            }
            return result;
        }

        private static ZipArchiveEntry GetEntry(ZipArchive zip, string path)
        {
            path = path.TrimStart('/');
            return zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));
        }

        private static string RichText(XElement si)
        {
            var sb = new StringBuilder();
            foreach (var t in si.Descendants().Where(x => x.Name.LocalName == "t" && x.Parent?.Name.LocalName != "rPh"))
                sb.Append(t.Value);
            return sb.ToString();
        }

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var list = new List<string>();
            var e = GetEntry(zip, "xl/sharedStrings.xml");
            if (e == null) return list;
            using var s = e.Open();
            using var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            r.MoveToContent();
            while (!r.EOF)
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "si") list.Add(RichText((XElement)XNode.ReadFrom(r)));
                else r.Read();
            }
            return list;
        }

        private static HashSet<int> ReadDateStyles(ZipArchive zip)
        {
            var set = new HashSet<int>();
            var e = GetEntry(zip, "xl/styles.xml");
            if (e == null) return set;
            var doc = new XmlDocument();
            using (var s = e.Open()) doc.Load(s);
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("m", NsMain);
            var customDate = new HashSet<int>();
            foreach (XmlElement nf in doc.SelectNodes("//m:numFmts/m:numFmt", ns))
            {
                var code = nf.GetAttribute("formatCode").ToLowerInvariant();
                code = System.Text.RegularExpressions.Regex.Replace(code, "\\[[^\\]]*\\]|\"[^\"]*\"", "");
                if ((code.Contains("d") || code.Contains("y") || code.Contains("j") || code.Contains("t")) && !code.Contains("0"))
                    customDate.Add(int.Parse(nf.GetAttribute("numFmtId"), CultureInfo.InvariantCulture));
            }
            int idx = 0;
            foreach (XmlElement xf in doc.SelectNodes("//m:cellXfs/m:xf", ns))
            {
                if (int.TryParse(xf.GetAttribute("numFmtId"), out var id) && ((id >= 14 && id <= 22) || (id >= 45 && id <= 47) || customDate.Contains(id)))
                    set.Add(idx);
                idx++;
            }
            return set;
        }

        private static string FindFirstSheet(ZipArchive zip)
        {
            var wb = GetEntry(zip, "xl/workbook.xml");
            if (wb == null) return "xl/worksheets/sheet1.xml";
            var doc = new XmlDocument();
            using (var s = wb.Open()) doc.Load(s);
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("m", NsMain);
            ns.AddNamespace("r", NsRel);
            var sheet = doc.SelectSingleNode("//m:sheets/m:sheet", ns) as XmlElement;
            var rid = sheet?.GetAttribute("id", NsRel);
            var rels = GetEntry(zip, "xl/_rels/workbook.xml.rels");
            if (string.IsNullOrEmpty(rid) || rels == null) return "xl/worksheets/sheet1.xml";
            var rdoc = new XmlDocument();
            using (var s = rels.Open()) rdoc.Load(s);
            foreach (XmlElement rel in rdoc.GetElementsByTagName("Relationship"))
            {
                if (rel.GetAttribute("Id") != rid) continue;
                var target = rel.GetAttribute("Target");
                if (target.StartsWith("/")) return target.TrimStart('/');
                return "xl/" + target;
            }
            return "xl/worksheets/sheet1.xml";
        }

        public static void ParseRef(string r, out int row, out int col)
        {
            col = 0; int i = 0;
            while (i < r.Length && char.IsLetter(r[i])) { col = col * 26 + (char.ToUpperInvariant(r[i]) - 'A' + 1); i++; }
            col -= 1;
            row = int.Parse(r.Substring(i), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Schreibt eine einfache .xlsx-Datei (ZIP + XML, ohne Zusatzpakete).</summary>
    public sealed class XlsxWriter
    {
        public sealed class Sheet
        {
            public string Name;
            public List<object[]> Rows = new List<object[]>();
            public double[] ColumnWidths;
            public bool HeaderRow = true;
            public int[] NumberColumns = Array.Empty<int>(); // Spalten mit Zahlenformat #.##0,00
        }

        public readonly List<Sheet> Sheets = new List<Sheet>();

        public void Save(string path)
        {
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Write(zip, "[Content_Types].xml", ContentTypes());
                Write(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                    "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>" +
                    "</Relationships>");
                var now = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                Write(zip, "docProps/core.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
                    "<dc:title>Kostenstellen Plan-Ist</dc:title><dc:creator>Kostenstellen PlanIst</dc:creator>" +
                    "<dcterms:created xsi:type=\"dcterms:W3CDTF\">" + now + "</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">" + now + "</dcterms:modified></cp:coreProperties>");
                Write(zip, "docProps/app.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Kostenstellen PlanIst</Application></Properties>");
                Write(zip, "xl/workbook.xml", Workbook());
                Write(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
                Write(zip, "xl/styles.xml", Styles());
                for (int i = 0; i < Sheets.Count; i++) Write(zip, $"xl/worksheets/sheet{i + 1}.xml", SheetXml(Sheets[i]));
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static void Write(ZipArchive zip, string name, string content)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var s = e.Open();
            var b = new UTF8Encoding(false).GetBytes(content);
            s.Write(b, 0, b.Length);
        }

        private string ContentTypes()
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            sb.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>");
            sb.Append("<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>");
            for (int i = 0; i < Sheets.Count; i++)
                sb.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            sb.Append("</Types>");
            return sb.ToString();
        }

        private string Workbook()
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            for (int i = 0; i < Sheets.Count; i++)
                sb.Append($"<sheet name=\"{Esc(SheetName(Sheets[i].Name, i))}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            sb.Append("</sheets>");
            // Autofilter-Namen
            var dn = new StringBuilder();
            for (int i = 0; i < Sheets.Count; i++)
            {
                var sh = Sheets[i];
                if (!sh.HeaderRow || sh.Rows.Count == 0) continue;
                int cols = sh.Rows.Max(r => r.Length);
                dn.Append($"<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"{i}\" hidden=\"1\">'{Esc(SheetName(sh.Name, i).Replace("'", "''"))}'!$A$1:${ColName(cols - 1)}${sh.Rows.Count}</definedName>");
            }
            if (dn.Length > 0) sb.Append("<definedNames>").Append(dn).Append("</definedNames>");
            sb.Append("</workbook>");
            return sb.ToString();
        }

        private static string SheetName(string n, int i)
        {
            n = string.IsNullOrWhiteSpace(n) ? "Tabelle" + (i + 1) : n;
            foreach (var c in new[] { '\\', '/', '?', '*', '[', ']', ':' }) n = n.Replace(c, '_');
            return n.Length > 31 ? n.Substring(0, 31) : n;
        }

        private string WorkbookRels()
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 0; i < Sheets.Count; i++)
                sb.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
            sb.Append($"<Relationship Id=\"rId{Sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        // Stile: 0 = Standard, 1 = Kopfzeile fett, 2 = Zahl #,##0.00
        private static string Styles() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00\"/></numFmts>" +
            "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>" +
            "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF2F2F2\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
            "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border>" +
            "<border><left/><right/><top/><bottom style=\"thin\"><color rgb=\"FF404040\"/></bottom><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\"/>" +
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Standard\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

        private static string SheetXml(Sheet sh)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            int cols = sh.Rows.Count == 0 ? 1 : Math.Max(1, sh.Rows.Max(r => r.Length));
            sb.Append($"<dimension ref=\"A1:{ColName(cols - 1)}{Math.Max(1, sh.Rows.Count)}\"/>");
            if (sh.HeaderRow)
                sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            if (sh.ColumnWidths != null && sh.ColumnWidths.Length > 0)
            {
                sb.Append("<cols>");
                for (int i = 0; i < sh.ColumnWidths.Length; i++)
                    sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{sh.ColumnWidths[i].ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            var numCols = new HashSet<int>(sh.NumberColumns);
            for (int r = 0; r < sh.Rows.Count; r++)
            {
                sb.Append($"<row r=\"{r + 1}\">");
                var row = sh.Rows[r];
                for (int c = 0; c < row.Length; c++)
                {
                    var v = row[c];
                    if (v == null) continue;
                    string refName = ColName(c) + (r + 1);
                    int style = sh.HeaderRow && r == 0 ? 1 : numCols.Contains(c) ? 2 : 0;
                    string st = style != 0 ? $" s=\"{style}\"" : "";
                    switch (v)
                    {
                        case double d: sb.Append($"<c r=\"{refName}\"{st}><v>{d.ToString("R", CultureInfo.InvariantCulture)}</v></c>"); break;
                        case int i: sb.Append($"<c r=\"{refName}\"{(style == 1 ? st : "")}><v>{i.ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                        case long l: sb.Append($"<c r=\"{refName}\"{(style == 1 ? st : "")}><v>{l.ToString(CultureInfo.InvariantCulture)}</v></c>"); break;
                        default:
                            var s = v.ToString();
                            sb.Append($"<c r=\"{refName}\" t=\"inlineStr\"{(style == 1 ? st : "")}><is><t xml:space=\"preserve\">{Esc(s)}</t></is></c>");
                            break;
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");
            if (sh.HeaderRow && sh.Rows.Count > 0)
                sb.Append($"<autoFilter ref=\"A1:{ColName(cols - 1)}{sh.Rows.Count}\"/>");
            sb.Append("<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.78740157499999996\" bottom=\"0.78740157499999996\" header=\"0.3\" footer=\"0.3\"/>");
            sb.Append("</worksheet>");
            return sb.ToString();
        }

        public static string ColName(int c)
        {
            var s = "";
            c++;
            while (c > 0) { int m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; }
            return s;
        }

        private static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '&': sb.Append("&amp;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue;
                        sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }
    }
}
