using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using PlanIst.Model;

namespace PlanIst.Report
{
    public enum ReportView { Monthly = 0, Comparison = 1, Largest = 2 }

    public sealed class ReportOptions
    {
        public ReportView View = ReportView.Monthly;
        public Selection Sel = Selection.All;
        public int Year = DateTime.Today.Year;
        public int UpTo = 12;
        public Unit Unit = Unit.TEUR;
        public bool Costs = true;
        public bool Kpis = true;
        public bool ByGroups;
        public int Page;
        // nur in der Oberfläche
        public bool Interactive;
        public string SelObject;
        public int SelMonth = -1;
        public Comment SelComment;
        public Comment DragComment;
        public PointF DragDelta; // logische Pixel
    }

    public sealed class HitPoint
    {
        public RectangleF Rect;
        public string Object;
        public int Month;
        public string Label;
    }

    public sealed class MarkerHit
    {
        public Comment Comment;
        public PointF Center;
        public PointF DefaultCenter;
        public float Radius;
        public int Number;
    }

    public sealed class RenderResult
    {
        public readonly List<HitPoint> Points = new List<HitPoint>();
        public readonly List<MarkerHit> Markers = new List<MarkerHit>();
        public readonly List<(Comment Comment, RectangleF Rect)> FooterItems = new List<(Comment, RectangleF)>();
        public int PageCount = 1;
        public int Page;
        public RectangleF PrevPage, NextPage;
        public string Title;
    }

    /// <summary>
    /// Zeichnet die Auswertungen nach IBCS. Wird von der Oberfläche und für den PNG-Export verwendet.
    /// </summary>
    public sealed class ReportRenderer
    {
        // IBCS-Farben: nur Grau, Schwarz, Grün (gut) und Rot (schlecht)
        public static readonly Color Ink = Color.FromArgb(29, 29, 31);
        public static readonly Color AcColor = Color.FromArgb(64, 64, 66);
        public static readonly Color PlColor = Color.FromArgb(64, 64, 66);
        public static readonly Color Grey = Color.FromArgb(128, 128, 133);
        public static readonly Color LightLine = Color.FromArgb(222, 222, 226);
        public static readonly Color YearBg = Color.FromArgb(242, 242, 244);
        public static readonly Color Good = Color.FromArgb(44, 150, 72);
        public static readonly Color Bad = Color.FromArgb(214, 48, 39);
        public static readonly Color Neutral = Color.FromArgb(160, 160, 165);
        public static readonly Color MarkerColor = Color.FromArgb(38, 38, 40);
        public static readonly Color HighlightBg = Color.FromArgb(234, 234, 238);
        public static readonly Color SelectRing = Color.FromArgb(10, 132, 255);

        public static string FontFamilyName = "Segoe UI";

        private readonly Graphics g;
        private readonly float sc;
        private readonly DataStore ds;
        private readonly ReportOptions o;
        private readonly RenderResult res = new RenderResult();
        private readonly Dictionary<(float, bool), Font> fonts = new Dictionary<(float, bool), Font>();
        private readonly List<(Comment c, PointF def)> markerRequests = new List<(Comment, PointF)>();

        private ReportRenderer(Graphics g, float scale, DataStore ds, ReportOptions o)
        {
            this.g = g; sc = scale; this.ds = ds; this.o = o;
        }

        public static RenderResult Render(Graphics g, RectangleF bounds, float scale, DataStore ds, ReportOptions o)
        {
            var r = new ReportRenderer(g, scale, ds, o);
            try { r.Run(bounds); }
            finally { foreach (var f in r.fonts.Values) f.Dispose(); }
            return r.res;
        }

        /// <summary>Letzter Monat mit Ist-Werten in der Auswahl (0 = keiner).</summary>
        public static int DefaultUpTo(DataStore ds, Selection sel, int year)
        {
            var s = Series.Of(ds, sel, year);
            return s.LastIstMonth;
        }

        // ------------------------------------------------------------ Hilfen

        private float S(float v) => v * sc;

        private Font F(float px, bool bold = false)
        {
            var key = (px, bold);
            if (!fonts.TryGetValue(key, out var f))
            {
                try { f = new Font(FontFamilyName, S(px), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { f = new Font(FontFamily.GenericSansSerif, S(px), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
        }

        private static StringFormat Fmt0(StringAlignment h, StringAlignment v)
        {
            var sf = new StringFormat(StringFormat.GenericDefault) { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter };
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            return sf;
        }

        private void Text(string s, Font f, Color c, float x, float y, StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Near)
        {
            using var b = new SolidBrush(c);
            using var sf = Fmt0(h, v);
            g.DrawString(s, f, b, new PointF(x, y), sf);
        }

        private void TextBox(string s, Font f, Color c, RectangleF r, StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center)
        {
            using var b = new SolidBrush(c);
            using var sf = Fmt0(h, v);
            g.DrawString(s, f, b, r, sf);
        }

        private float W(string s, Font f)
        {
            using var sf = new StringFormat(StringFormat.GenericTypographic);
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            return g.MeasureString(s, f, PointF.Empty, sf).Width;
        }

        private void Fill(Color c, RectangleF r) { using var b = new SolidBrush(c); g.FillRectangle(b, r); }
        private void Line(Color c, float w, float x1, float y1, float x2, float y2)
        {
            using var p = new Pen(c, w);
            g.DrawLine(p, x1, y1, x2, y2);
        }

        private Color DeltaColor(double d)
        {
            if (Fmt.IsZero(d, o.Unit)) return Neutral;
            bool good = o.Costs ? d < 0 : d > 0;
            return good ? Good : Bad;
        }

        private Color PctColor(double? p)
        {
            if (Fmt.IsZeroPct(p)) return Neutral;
            bool good = o.Costs ? p.Value < 0 : p.Value > 0;
            return good ? Good : Bad;
        }

        private string What => (o.Costs ? "Kosten" : "Werte") + " in " + Fmt.UnitName(o.Unit);

        private static RectangleF Norm(float x1, float y1, float x2, float y2) =>
            RectangleF.FromLTRB(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));

        private void RequestMarker(string obj, int month, PointF def)
        {
            var c = ds.FindComment(obj, o.Year, month);
            if (c != null) markerRequests.Add((c, def));
        }

        // ------------------------------------------------------------ Ablauf

        private void Run(RectangleF b)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Fill(Color.White, b);

            var pad = S(22);
            var area = RectangleF.FromLTRB(b.Left + pad, b.Top + S(16), b.Right - pad, b.Bottom - S(14));
            if (area.Width < S(200) || area.Height < S(160)) return;

            if (ds.CostCenters.Count == 0)
            {
                Text("Noch keine Kostenstellen", F(16, true), Ink, b.Left + b.Width / 2, b.Top + b.Height / 2 - S(12), StringAlignment.Center, StringAlignment.Center);
                Text("Lege links mit „+“ eine Kostenstelle an oder importiere Ist-Werte.", F(13), Grey, b.Left + b.Width / 2, b.Top + b.Height / 2 + S(12), StringAlignment.Center, StringAlignment.Center);
                return;
            }

            var an = Analysis.Of(ds, o.Sel, o.Year, o.UpTo);

            // Zeilen der Balkenansichten vorab bestimmen (für Seiten und Kommentare)
            List<RowItem> rows = null;
            string wer = o.Sel.Title(ds);
            if (o.View == ReportView.Comparison) rows = ComparisonRows(ref wer);
            else if (o.View == ReportView.Largest) rows = LargestRows();
            // Vergleich einer Einzel-KST zeigt ihre Gruppe: Kacheln passend zum Titel
            if (o.View == ReportView.Comparison && o.Sel.Kind == SelKind.Cost) an = Analysis.Of(ds, comparisonBasis, o.Year, o.UpTo);

            // Titelblock (IBCS: Wer, Was, Wann)
            string scen, wann;
            if (o.View == ReportView.Monthly)
            {
                scen = an.HasAc ? "PL, AC, ΔPL, ΔPL%" : "PL";
                wann = "Jan–Dez " + o.Year;
            }
            else
            {
                scen = "AC, PL, ΔPL, ΔPL%";
                wann = (an.UpTo > 0 ? Fmt.Range(1, an.UpTo) : "kein Ist") + " " + o.Year;
            }
            string was = What + (o.View == ReportView.Comparison ? ", kumuliert" : o.View == ReportView.Largest ? ", größte Abweichungen kumuliert" : "");
            float y = area.Top;
            Text(wer, F(17, true), Ink, area.Left, y);
            y += S(24);
            Text(was, F(13), Ink, area.Left, y);
            y += S(19);
            Text(scen + " | " + wann, F(13), Ink, area.Left, y);
            y += S(19);
            res.Title = wer + " – " + was + " – " + scen + " | " + wann;

            // Kennzahlen-Kacheln
            if (o.Kpis && area.Height > S(420))
            {
                y += S(10);
                DrawTiles(new RectangleF(area.Left, y, area.Width, S(96)), an);
                y += S(96);
            }
            y += S(18);

            // Kommentarliste unten: Platz vorab schätzen
            int commentCount = CountComments(rows);
            float footerLine = S(19);
            float footerH = 0;
            // Monatsverlauf: Kommentare rechts neben dem Diagramm
            bool side = rows == null && area.Width > S(560);
            float sideW = side ? Math.Clamp(area.Width * 0.24f, S(180), S(340)) : 0;
            if (commentCount > 0 && !side)
            {
                int maxLines = Math.Max(1, (int)((area.Bottom - y) * 0.28f / footerLine));
                footerH = Math.Min(commentCount, maxLines) * footerLine + S(14);
            }
            float pagerH = 0;

            var chart = RectangleF.FromLTRB(area.Left, y, area.Right - (side ? sideW + S(24) : 0), area.Bottom - footerH);
            if (rows != null)
            {
                pagerH = S(0);
                DrawRows(chart, rows, an);
            }
            else DrawMonthly(chart, an);

            // Kommentarmarken nummerieren und zeichnen
            var ordered = o.View == ReportView.Monthly
                ? markerRequests.OrderBy(m => m.def.X).ThenBy(m => m.def.Y).ToList()
                : markerRequests.OrderBy(m => m.def.Y).ThenBy(m => m.def.X).ToList();
            int n = 0;
            foreach (var (c, def) in ordered)
            {
                n++;
                // Verschieben gilt nur im Monatsverlauf; in den Balkenansichten steht die Marke am Kommentar
                var off = o.View == ReportView.Monthly ? new PointF(c.Dx, c.Dy) : PointF.Empty;
                if (o.DragComment == c) off = new PointF(c.Dx + o.DragDelta.X, c.Dy + o.DragDelta.Y);
                float rad = S(9);
                // Versatz gilt ab der Standardposition; die Marke bleibt immer im Diagrammbereich
                var center = new PointF(
                    Math.Clamp(def.X + S(off.X), chart.Left + rad, Math.Max(chart.Left + rad, chart.Right - rad)),
                    Math.Clamp(def.Y + S(off.Y), chart.Top + rad, Math.Max(chart.Top + rad, chart.Bottom - rad)));
                DrawMarker(center, rad, n, o.Interactive && o.SelComment == c);
                res.Markers.Add(new MarkerHit { Comment = c, Center = center, DefaultCenter = def, Radius = rad, Number = n });
            }

            // Kommentartexte nummeriert rechts neben dem Diagramm (Monatsverlauf)
            if (side)
            {
                var panel = RectangleF.FromLTRB(area.Right - sideW, y, area.Right, area.Bottom);
                float py = panel.Top;
                Text("Kommentare", F(12.5f, true), Ink, panel.Left, py);
                py += S(24);
                if (ordered.Count == 0)
                {
                    string leer = o.Interactive ? "Noch keine Kommentare. Mit „Kommentar…“ einen Monat kommentieren." : "Keine Kommentare";
                    using var gb = new SolidBrush(Grey);
                    g.DrawString(leer, F(12.5f), gb, new RectangleF(panel.Left, py, panel.Width, S(60)));
                }
                var ft = F(12.5f);
                float tw = panel.Width - S(26);
                for (int i = 0; i < ordered.Count; i++)
                {
                    var c = ordered[i].c;
                    var txt = CommentLabel(c) + c.Text;
                    float th;
                    using (var sf = new StringFormat(StringFormat.GenericDefault)) th = g.MeasureString(txt, ft, (int)tw, sf).Height;
                    bool last = py + Math.Max(th, S(18)) > panel.Bottom - S(20) && i < ordered.Count - 1;
                    if (py + S(18) > panel.Bottom) break;
                    if (last)
                    {
                        Text($"… und {ordered.Count - i} weitere Kommentare", ft, Grey, panel.Left + S(26), py);
                        break;
                    }
                    th = Math.Min(th, panel.Bottom - py);
                    var itemRect = new RectangleF(panel.Left - S(4), py - S(3), panel.Width + S(4), Math.Max(th, S(18)) + S(6));
                    if (o.Interactive && o.SelComment == c) Fill(HighlightBg, itemRect);
                    DrawMarker(new PointF(panel.Left + S(9), py + S(9)), S(7.5f), i + 1, false);
                    using (var ib = new SolidBrush(Ink))
                    using (var sf = new StringFormat(StringFormat.GenericDefault) { Trimming = StringTrimming.EllipsisWord })
                        g.DrawString(txt, ft, ib, new RectangleF(panel.Left + S(26), py, tw, th + S(1)), sf);
                    res.FooterItems.Add((c, itemRect));
                    py += Math.Max(th, S(18)) + S(10);
                }
            }

            // Kommentartexte nummeriert unter dem Diagramm
            if (ordered.Count > 0 && !side)
            {
                float fy = area.Bottom - footerH + S(12);
                int maxLines = (int)((footerH - S(14)) / footerLine);
                for (int i = 0; i < ordered.Count && i < maxLines; i++)
                {
                    var c = ordered[i].c;
                    bool last = i == maxLines - 1 && ordered.Count > maxLines;
                    var rowRect = new RectangleF(area.Left, fy + i * footerLine, area.Width, footerLine);
                    if (o.Interactive && o.SelComment == c) Fill(HighlightBg, rowRect);
                    DrawMarker(new PointF(area.Left + S(9), rowRect.Top + footerLine / 2), S(7.5f), i + 1, false);
                    var txt = last ? $"… und {ordered.Count - maxLines + 1} weitere Kommentare" : CommentLabel(c) + c.Text.Replace("\n", " · ");
                    TextBox(txt, F(12.5f), Ink, RectangleF.FromLTRB(area.Left + S(24), rowRect.Top, area.Right, rowRect.Bottom), StringAlignment.Near, StringAlignment.Center);
                    res.FooterItems.Add((c, rowRect));
                }
            }
            _ = pagerH;
        }

        private string CommentLabel(Comment c)
        {
            if (o.View == ReportView.Monthly)
                return c.Month == 0 ? "Jahr: " : Fmt.MonthShort[c.Month] + ": ";
            if (c.Month > 0) return Fmt.MonthShort[c.Month] + ": ";
            var sel = Selection.FromObject(c.Object);
            if (sel == o.Sel && o.View != ReportView.Comparison) return "Summe: ";
            return (sel.Kind == SelKind.Cost ? sel.Key : sel.Title(ds)) + ": ";
        }

        private int CountComments(List<RowItem> rows)
        {
            if (rows == null)
            {
                var obj = o.Sel.Object;
                return ds.Comments.Count(c => c.Object == obj && c.Year == o.Year);
            }
            return rows.Count(r => r.Object != null && ds.FindComment(r.Object, o.Year, r.Month) != null);
        }

        private void DrawMarker(PointF c, float r, int n, bool selected)
        {
            if (selected)
            {
                using var ring = new Pen(SelectRing, S(2.2f));
                g.DrawEllipse(ring, c.X - r - S(3), c.Y - r - S(3), 2 * (r + S(3)), 2 * (r + S(3)));
            }
            using (var b = new SolidBrush(MarkerColor)) g.FillEllipse(b, c.X - r, c.Y - r, 2 * r, 2 * r);
            var f = F(r / sc * 1.18f, true);
            using var wb = new SolidBrush(Color.White);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(n.ToString(), f, wb, new RectangleF(c.X - r - S(2), c.Y - r + S(0.5f), 2 * r + S(4), 2 * r), sf);
        }

        // ------------------------------------------------------------ Kacheln

        private void DrawTiles(RectangleF r, Analysis an)
        {
            float gap = S(12);
            float w = (r.Width - 3 * gap) / 4;
            var u = o.Unit;
            string range = an.UpTo > 0 ? Fmt.Range(1, an.UpTo) : "–";

            // 1: Ist kumuliert gegen Plan
            Tile(new RectangleF(r.Left, r.Top, w, r.Height),
                "AC " + range + " " + o.Year,
                an.HasAc ? Fmt.Num(an.AcCum, u) : "–",
                an.HasAc ? new[] { ("PL " + Fmt.Num(an.PlCum, u) + "   ΔPL ", Grey), (Fmt.Signed(an.DeltaCum, u), DeltaColor(an.DeltaCum)), ("   ", Grey), (Fmt.Pct(an.DeltaCumPct) + " %", PctColor(an.DeltaCumPct)) }
                         : new[] { ("noch keine Ist-Werte", Grey) },
                null);

            // 2: Erwartung Jahresende
            Tile(new RectangleF(r.Left + (w + gap), r.Top, w, r.Height),
                an.UpTo >= 12 ? "AC Jahr " + o.Year : "Erwartung Jahresende (FC)",
                Fmt.Num(an.YearValue, u),
                new[] { ("PL " + Fmt.Num(an.PlYear, u) + "   ΔPL ", Grey), (Fmt.Signed(an.DeltaYear, u), DeltaColor(an.DeltaYear)), ("   ", Grey), (Fmt.Pct(an.DeltaYearPct) + " %", PctColor(an.DeltaYearPct)) },
                an.UpTo >= 12 ? "volles Ist" : "FC = AC " + range + " + PL " + Fmt.Range(an.UpTo + 1, 12));

            // 3: Restbudget
            if (an.RestMonths > 0)
            {
                double d = an.RestPerMonth.Value - an.PlanPerMonth.Value;
                Color c = Fmt.IsZero(d, u) ? Neutral : ((o.Costs ? d > 0 : d < 0) ? Good : Bad);
                Tile(new RectangleF(r.Left + 2 * (w + gap), r.Top, w, r.Height),
                    "Restbudget " + Fmt.Range(an.UpTo + 1, 12),
                    Fmt.Num(an.RestBudget, u),
                    new[] { ("je Monat " + Fmt.Num(an.RestPerMonth.Value, u) + " · PL " + Fmt.Num(an.PlanPerMonth.Value, u), Grey) },
                    null, (Fmt.Signed(d, u) + " je Monat ggü. PL", c));
            }
            else
            {
                double rb = an.RestBudget;
                Tile(new RectangleF(r.Left + 2 * (w + gap), r.Top, w, r.Height),
                    "Restbudget", Fmt.Num(rb, u),
                    new[] { ("keine Restmonate", Grey) }, null);
            }

            // 4: Ist gegen Vorjahr
            if (an.CmpMonths > 0)
            {
                double d = an.AcCmp - an.PyCmp;
                var p = Analysis.Pct(d, an.PyCmp);
                string hint = an.CmpMonths < an.AcMonths ? $"nur {an.CmpMonths} von {an.AcMonths} Monaten" : $"{an.CmpMonths} Monate verglichen";
                Tile(new RectangleF(r.Left + 3 * (w + gap), r.Top, w, r.Height),
                    "AC gegen Vorjahr (PY " + (o.Year - 1) + ")",
                    Fmt.Num(an.AcCmp, u),
                    new[] { ("PY " + Fmt.Num(an.PyCmp, u) + "   ΔPY ", Grey), (Fmt.Signed(d, u), DeltaColor(d)), ("   ", Grey), (Fmt.Pct(p) + " %", PctColor(p)) },
                    hint);
            }
            else
            {
                Tile(new RectangleF(r.Left + 3 * (w + gap), r.Top, w, r.Height),
                    "AC gegen Vorjahr (PY " + (o.Year - 1) + ")", "–",
                    new[] { (an.AcMonths == 0 ? "noch keine Ist-Werte" : "Vorjahr fehlt", Grey) }, null);
            }
        }

        private void Tile(RectangleF r, string label, string value, (string, Color)[] line, string hint, (string, Color)? line2 = null)
        {
            using (var path = RoundRect(r, S(8)))
            {
                using var b = new SolidBrush(Color.FromArgb(250, 250, 251));
                g.FillPath(b, path);
                using var p = new Pen(LightLine, S(1));
                g.DrawPath(p, path);
            }
            float x = r.Left + S(14), y = r.Top + S(9);
            var maxW = r.Width - S(24);
            TextBox(label, F(12), Grey, new RectangleF(x, y, maxW, S(17)));
            y += S(18);
            TextBox(value, F(21, true), Ink, new RectangleF(x, y, maxW, S(28)));
            y += S(30);
            float lx = x;
            var f = F(12);
            foreach (var (t, c) in line)
            {
                if (lx > r.Right - S(12)) break;
                TextBox(t, f, c, RectangleF.FromLTRB(lx, y, r.Right - S(10), y + S(17)));
                lx += W(t, f);
            }
            y += S(17);
            if (line2.HasValue) TextBox(line2.Value.Item1, F(11.5f), line2.Value.Item2, new RectangleF(x, y, maxW, S(16)));
            else if (hint != null) TextBox(hint, F(11.5f), Grey, new RectangleF(x, y, maxW, S(16)));
        }

        public static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------ Monatsverlauf

        private void DrawMonthly(RectangleF R, Analysis an)
        {
            var u = o.Unit;
            var cur = an.Cur;
            string obj = o.Sel.Object;
            // Jahreswerte als graues Band unter dem Diagramm
            float bandH = R.Height < S(320) ? S(44) : S(58);
            var yearRect = RectangleF.FromLTRB(R.Left, R.Bottom - bandH, R.Right, R.Bottom);
            R = RectangleF.FromLTRB(R.Left, R.Top, R.Right, yearRect.Top - S(12));
            float labelW = S(50);
            float monthsLeft = R.Left + labelW;
            float monthsRight = R.Right - S(4);
            float w = (monthsRight - monthsLeft) / 12f;
            float lh = S(16);
            float axisH = S(22);

            // Werte
            var ac = new double?[13];
            var pl = new double[13];
            var dl = new double?[13];
            var pc = new double?[13];
            double maxCol = 0, maxDp = 0, maxDn = 0, pPos = 0, pNeg = 0;
            for (int m = 1; m <= 12; m++)
            {
                ac[m] = an.AcMonth(m);
                pl[m] = cur.Plan[m] ?? 0;
                maxCol = Math.Max(maxCol, Math.Max(Math.Max(0, pl[m]), Math.Max(0, ac[m] ?? 0)));
                if (ac[m].HasValue)
                {
                    dl[m] = ac[m].Value - pl[m];
                    pc[m] = Analysis.Pct(dl[m].Value, pl[m]);
                    maxDp = Math.Max(maxDp, dl[m].Value);
                    maxDn = Math.Max(maxDn, -dl[m].Value);
                    if (pc[m].HasValue) { pPos = Math.Max(pPos, pc[m].Value); pNeg = Math.Max(pNeg, -pc[m].Value); }
                }
            }
            bool anyAc = an.HasAc;

            // Höhen
            float top = R.Top;
            float pinsH = anyAc ? Math.Clamp(R.Height * 0.17f, S(48), S(96)) : 0;
            float gap = anyAc ? S(10) : 0;
            float rest = R.Height - pinsH - gap - axisH;
            float fixedPx = anyAc ? (2 * lh + S(12) + 2 * lh) : lh + S(4);
            double denom = maxCol + (anyAc ? maxDp + maxDn : 0);
            float s = denom > 0 ? (float)((rest - fixedPx) / denom) : 0;
            if (s < 0) s = 0;

            float pinsTop = top;
            float deltaTop = top + pinsH + gap;
            float deltaH = anyAc ? (float)((maxDp + maxDn) * s) + 2 * lh : 0;
            float deltaBase = deltaTop + lh + (float)(maxDp * s);
            float axisY = R.Bottom - axisH;

            // Jahresband (grau, nur Zahlen)
            Fill(YearBg, yearRect);
            res.Points.Add(new HitPoint { Rect = yearRect, Object = obj, Month = 0, Label = "Jahr " + o.Year });

            // Auswahl hervorheben (nur Oberfläche)
            if (o.Interactive && o.SelObject == obj && o.SelMonth >= 1)
            {
                float xc = monthsLeft + (o.SelMonth - 0.5f) * w;
                Fill(HighlightBg, RectangleF.FromLTRB(xc - w / 2 + S(1), R.Top, xc + w / 2 - S(1), R.Bottom));
            }
            if (o.Interactive && o.SelObject == obj && o.SelMonth == 0)
            {
                using var p = new Pen(SelectRing, S(1.5f));
                g.DrawRectangle(p, yearRect.Left + S(1), yearRect.Top + S(1), yearRect.Width - S(2), yearRect.Height - S(2));
            }

            var fLbl = F(11.5f);
            var fBand = F(11.5f, true);

            // --- ΔPL%-Nadeln
            if (anyAc)
            {
                float avail = pinsH - 2 * lh;
                double ptot = pPos + pNeg;
                float pBase = pinsTop + lh + (ptot > 0 ? (float)(avail * pPos / ptot) : avail / 2);
                double ps = ptot > 0 ? avail / ptot : 0;
                Line(AcColor, S(1), monthsLeft, pBase, monthsRight, pBase);
                Text("ΔPL%", fBand, Ink, R.Left, pBase, StringAlignment.Near, StringAlignment.Center);
                for (int m = 1; m <= 12; m++)
                {
                    if (!pc[m].HasValue) continue;
                    float xc = monthsLeft + (m - 0.5f) * w;
                    float len = (float)(pc[m].Value * ps);
                    var col = PctColor(pc[m]);
                    float yEnd = pBase - len;
                    using (var p = new Pen(col, S(2.2f))) g.DrawLine(p, xc, pBase, xc, yEnd);
                    float hs = S(3.6f);
                    using (var b = new SolidBrush(col)) g.FillEllipse(b, xc - hs, yEnd - hs, 2 * hs, 2 * hs);
                    var lbl = Fmt.Pct(pc[m]);
                    if (len >= 0) Text(lbl, fLbl, Ink, xc, yEnd - S(4), StringAlignment.Center, StringAlignment.Far);
                    else Text(lbl, fLbl, Ink, xc, yEnd + S(4), StringAlignment.Center, StringAlignment.Near);
                }
            }

            // --- ΔPL-Balken
            if (anyAc)
            {
                Line(AcColor, S(1), monthsLeft, deltaBase, monthsRight, deltaBase);
                Text("ΔPL", fBand, Ink, R.Left, deltaBase, StringAlignment.Near, StringAlignment.Center);
                float bw = w * 0.55f;
                for (int m = 1; m <= 12; m++)
                {
                    if (!dl[m].HasValue) continue;
                    float xc = monthsLeft + (m - 0.5f) * w;
                    float h = (float)(dl[m].Value * s);
                    var rect = Norm(xc - bw / 2, deltaBase, xc + bw / 2, deltaBase - h);
                    if (rect.Height < S(1) && !Fmt.IsZero(dl[m].Value, u)) rect = new RectangleF(rect.X, deltaBase - (h >= 0 ? S(1) : 0), rect.Width, S(1));
                    Fill(DeltaColor(dl[m].Value), rect);
                    var lbl = Fmt.Signed(dl[m].Value, u);
                    if (h >= 0) Text(lbl, fLbl, Ink, xc, rect.Top - S(2), StringAlignment.Center, StringAlignment.Far);
                    else Text(lbl, fLbl, Ink, xc, rect.Bottom + S(2), StringAlignment.Center, StringAlignment.Near);
                }
            }

            // --- Säulen AC / PL
            Line(AcColor, S(1.2f), monthsLeft, axisY, monthsRight, axisY);
            Text(anyAc ? "AC\nPL" : "PL", fBand, Ink, R.Left, axisY - S(6), StringAlignment.Near, StringAlignment.Far);
            float cw = w * 0.56f;
            float off = cw * 0.2f;
            using (var plPen = new Pen(PlColor, S(1.4f)))
            using (var acBrush = new SolidBrush(AcColor))
            {
                for (int m = 1; m <= 12; m++)
                {
                    float xc = monthsLeft + (m - 0.5f) * w;
                    float hPl = (float)(Math.Max(0, pl[m]) * s);
                    float topMost;
                    if (ac[m].HasValue)
                    {
                        float hAc = (float)(Math.Max(0, ac[m].Value) * s);
                        // PL als Rahmen, leicht nach links versetzt hinter AC
                        var rp = new RectangleF(xc - cw / 2 - off, axisY - hPl, cw, hPl);
                        if (hPl > 0)
                        {
                            Fill(Color.White, rp);
                            g.DrawRectangle(plPen, rp.X, rp.Y, rp.Width, rp.Height);
                        }
                        var ra = new RectangleF(xc - cw / 2 + off * 0.3f, axisY - hAc, cw, hAc);
                        g.FillRectangle(acBrush, ra);
                        topMost = Math.Min(rp.Top, ra.Top);
                        Text(Fmt.Num(ac[m].Value, u), fLbl, Ink, xc + off * 0.3f, topMost - S(2), StringAlignment.Center, StringAlignment.Far);
                        if (cur.Plan[m].HasValue)
                            Text(Fmt.Num(pl[m], u), fLbl, Grey, xc + off * 0.3f, topMost - S(2) - lh, StringAlignment.Center, StringAlignment.Far);
                    }
                    else
                    {
                        var rp = new RectangleF(xc - cw / 2, axisY - hPl, cw, hPl);
                        if (hPl > 0)
                        {
                            Fill(Color.White, rp);
                            g.DrawRectangle(plPen, rp.X, rp.Y, rp.Width, rp.Height);
                        }
                        topMost = rp.Top;
                        if (cur.Plan[m].HasValue)
                            Text(Fmt.Num(pl[m], u), fLbl, Grey, xc, topMost - S(2), StringAlignment.Center, StringAlignment.Far);
                    }
                    Text(Fmt.MonthShort[m], F(12, m == an.UpTo && an.UpTo < 12), m <= an.UpTo ? Ink : Grey, xc, axisY + S(4), StringAlignment.Center, StringAlignment.Near);
                    res.Points.Add(new HitPoint
                    {
                        Rect = RectangleF.FromLTRB(xc - w / 2, R.Top, xc + w / 2, R.Bottom),
                        Object = obj, Month = m, Label = Fmt.MonthLong[m] + " " + o.Year
                    });
                    RequestMarker(obj, m, new PointF(xc + W(Fmt.MonthShort[m], F(12, true)) / 2 + S(12), axisY + S(12)));
                }
            }
            // Trennlinie nach dem letzten Ist-Monat
            if (anyAc && an.UpTo < 12)
            {
                float xs = monthsLeft + an.UpTo * w;
                using var p = new Pen(LightLine, S(1)) { DashStyle = DashStyle.Dash };
                g.DrawLine(p, xs, deltaTop, xs, axisY);
            }

            // --- Jahreswerte als Zahlen unter dem Diagramm
            bool full = an.UpTo >= 12;
            bool compact = bandH < S(50);
            float bx = yearRect.Left + S(14);
            float cy = yearRect.Top + yearRect.Height / 2;
            Text("Jahr " + o.Year, F(13.5f, true), Ink, bx, cy, StringAlignment.Near, StringAlignment.Center);
            bx += W("Jahr " + o.Year, F(13.5f, true)) + S(28);
            var cells = new System.Collections.Generic.List<(string label, string value, Color color, bool bold)>();
            if (an.HasAc) cells.Add(("AC " + Fmt.Range(1, an.UpTo), Fmt.Num(an.AcCum, u), Ink, full));
            if (!full) cells.Add(("FC", Fmt.Num(an.Fc, u), Ink, true));
            cells.Add(("PL", Fmt.Num(an.PlYear, u), Ink, false));
            cells.Add(("ΔPL", Fmt.Signed(an.DeltaYear, u), DeltaColor(an.DeltaYear), true));
            cells.Add(("ΔPL%", Fmt.Pct(an.DeltaYearPct), PctColor(an.DeltaYearPct), true));
            string hint = full ? "Δ: AC gegen PL" : an.HasAc ? "FC = AC + Rest-PL · Δ: FC gegen PL" : "FC = AC + Rest-PL";
            float hintW = W(hint, F(11.5f));
            float markerSpace = S(30);
            float cellsRight = yearRect.Right - markerSpace - hintW - S(20);
            var widths = new System.Collections.Generic.List<float>();
            float sum = 0;
            foreach (var (label, value, color, bold) in cells)
            {
                float cwid = compact ? W(label, F(11.5f)) + S(6) + W(value, F(13, bold))
                                     : Math.Max(W(label, F(11.5f)), W(value, F(14, bold)));
                widths.Add(cwid);
                sum += cwid;
            }
            bool showHint = sum + (cells.Count - 1) * S(16) <= cellsRight - bx;
            if (!showHint) cellsRight = yearRect.Right - markerSpace;
            float cellGap = cells.Count > 1 ? Math.Max(S(4), Math.Min(S(80), (cellsRight - bx - sum) / (cells.Count - 1))) : 0;
            for (int i = 0; i < cells.Count; i++)
            {
                var (label, value, color, bold) = cells[i];
                if (compact)
                {
                    Text(label, F(11.5f), Grey, bx, cy, StringAlignment.Near, StringAlignment.Center);
                    Text(value, F(13, bold), color, bx + W(label, F(11.5f)) + S(6), cy, StringAlignment.Near, StringAlignment.Center);
                }
                else
                {
                    Text(label, F(11.5f), Grey, bx, cy - S(1), StringAlignment.Near, StringAlignment.Far);
                    Text(value, F(14, bold), color, bx, cy + S(1), StringAlignment.Near, StringAlignment.Near);
                }
                bx += widths[i] + cellGap;
            }
            if (showHint) Text(hint, F(11.5f), Grey, yearRect.Right - markerSpace, cy, StringAlignment.Far, StringAlignment.Center);
            RequestMarker(obj, 0, new PointF(yearRect.Right - S(15), cy));
            _ = deltaH;
        }

        // ------------------------------------------------------------ Zeilenansichten

        private sealed class RowItem
        {
            public string Label;
            public string Object; // für Kommentare (null = nicht kommentierbar)
            public int Month;     // 0 = kumuliert
            public double Ac, Pl;
            public bool HasAc, HasPl;
            public bool IsTotal, IsRest, Bold;
            public double Delta => Ac - Pl;
            public double? Pct => Analysis.Pct(Delta, Pl);
        }

        private RowItem RowFor(string label, string obj, IEnumerable<CostCenter> members)
        {
            var s = Series.Of(ds, members, o.Year);
            int upTo = o.UpTo;
            return new RowItem
            {
                Label = label, Object = obj,
                Ac = s.IstSum(1, upTo), Pl = s.PlanSum(1, upTo),
                HasAc = s.AnyIst(1, upTo), HasPl = s.AnyPlan(1, upTo),
            };
        }

        private Selection comparisonBasis;

        private List<RowItem> ComparisonRows(ref string wer)
        {
            var rows = new List<RowItem>();
            Selection basis = o.Sel;
            if (o.Sel.Kind == SelKind.Cost)
            {
                var k = ds.FindCostCenter(o.Sel.Key);
                basis = k == null || string.IsNullOrEmpty(k.Group) ? Selection.Ungrouped : Selection.Group(k.Group);
                wer = basis.Title(ds);
            }
            comparisonBasis = basis;
            if (basis.Kind == SelKind.All && o.ByGroups)
            {
                foreach (var gname in ds.Groups)
                {
                    var mem = ds.InGroup(gname).ToList();
                    rows.Add(RowFor(gname + " (" + mem.Count + ")", "G:" + gname, mem));
                }
                if (ds.HasUngrouped)
                {
                    var mem = ds.InGroup("").ToList();
                    rows.Add(RowFor("Ohne Gruppe (" + mem.Count + ")", "U", mem));
                }
            }
            else
            {
                foreach (var k in basis.Members(ds))
                {
                    var r = RowFor(k.Display, "K:" + k.Nr, new[] { k });
                    r.Bold = o.Sel.Kind == SelKind.Cost && k.Nr == o.Sel.Key;
                    rows.Add(r);
                }
            }
            var tot = RowFor("Summe", basis.Object, basis.Members(ds));
            tot.IsTotal = true;
            rows.Add(tot);
            return rows;
        }

        private List<RowItem> LargestRows()
        {
            var items = new List<RowItem>();
            if (o.Sel.Kind == SelKind.Cost)
            {
                var s = Series.Of(ds, o.Sel, o.Year);
                for (int m = 1; m <= o.UpTo; m++)
                {
                    if (!s.Ist[m].HasValue) continue;
                    items.Add(new RowItem { Label = Fmt.MonthLong[m], Object = o.Sel.Object, Month = m, Ac = s.Ist[m].Value, Pl = s.Plan[m] ?? 0, HasAc = true, HasPl = s.Plan[m].HasValue });
                }
            }
            else
            {
                foreach (var k in o.Sel.Members(ds))
                {
                    var r = RowFor(k.Display, "K:" + k.Nr, new[] { k });
                    if (r.HasAc || r.HasPl) items.Add(r); // ohne Ist: Abweichung = −Plan, wie in der Summe
                }
            }
            items = items.OrderByDescending(r => Math.Abs(r.Delta)).ThenBy(r => r.Label).ToList();
            var rows = new List<RowItem>();
            int top = Math.Min(items.Count, LargestTopN);
            rows.AddRange(items.Take(top));
            if (items.Count > top)
            {
                var rest = items.Skip(top).ToList();
                rows.Add(new RowItem
                {
                    Label = $"Übrige ({rest.Count})", Object = null, IsRest = true,
                    Ac = rest.Sum(r => r.Ac), Pl = rest.Sum(r => r.Pl), HasAc = true, HasPl = true,
                });
            }
            var tot = RowFor("Summe", o.Sel.Object, o.Sel.Members(ds));
            tot.IsTotal = true;
            rows.Add(tot);
            return rows;
        }

        /// <summary>Anzahl einzeln gezeigter größter Abweichungen.</summary>
        public static int LargestTopN = 10;

        private void DrawRows(RectangleF R, List<RowItem> all, Analysis an)
        {
            var u = o.Unit;
            float headerH = S(26);
            float minRow = S(27), maxRow = S(40);
            var body = all.Where(r => !r.IsTotal).ToList();
            var total = all.FirstOrDefault(r => r.IsTotal);
            float availH = R.Height - headerH - S(8);
            int perPage = Math.Max(1, (int)((availH - minRow - S(6)) / minRow));
            int pages = Math.Max(1, (int)Math.Ceiling(body.Count / (double)perPage));
            int page = Math.Clamp(o.Page, 0, pages - 1);
            res.PageCount = pages;
            res.Page = page;
            var pageRows = body.Skip(page * perPage).Take(perPage).ToList();
            float rh = Math.Clamp((availH - S(6)) / Math.Max(1, pageRows.Count + 1), minRow, maxRow);

            if (an.UpTo <= 0)
            {
                Text("Noch keine Ist-Werte für " + o.Year + " – der kumulierte Vergleich braucht mindestens einen Ist-Monat.", F(13), Grey, R.Left, R.Top + S(10));
                return;
            }

            // Skalen (gleiche Einheit → gleiche Skala für AC/PL und ΔPL)
            double maxVal = 0, maxDp = 0, maxDn = 0, pPos = 0, pNeg = 0;
            foreach (var r in body)
            {
                maxVal = Math.Max(maxVal, Math.Max(Math.Max(0, r.Ac), Math.Max(0, r.Pl)));
                if (r.HasAc) { maxDp = Math.Max(maxDp, r.Delta); maxDn = Math.Max(maxDn, -r.Delta); }
            }
            if (body.Count == 0 && total != null)
            {
                maxVal = Math.Max(total.Ac, total.Pl);
                maxDp = Math.Max(0, total.Delta); maxDn = Math.Max(0, -total.Delta);
            }
            foreach (var r in all)
            {
                if (!r.HasAc || !r.Pct.HasValue) continue;
                pPos = Math.Max(pPos, r.Pct.Value); pNeg = Math.Max(pNeg, -r.Pct.Value);
            }

            bool narrow = R.Width < S(820);
            float labelW = Math.Clamp(R.Width * 0.2f, narrow ? S(100) : S(130), S(250));
            float commentW = Math.Clamp(R.Width * 0.2f, narrow ? S(90) : S(120), S(300));
            float pinsW = Math.Clamp(R.Width * 0.14f, narrow ? S(90) : S(110), S(190));
            float colGap = S(14);
            // Platz für Wertbeschriftungen nach der breitesten tatsächlichen Zahl
            float valLbl = S(62);
            foreach (var r in all)
            {
                var fnt = F(11.5f, r.IsTotal || r.Bold);
                valLbl = Math.Max(valLbl, W(Fmt.Num(r.Ac, u), fnt) + S(8));
                if (r.HasAc) valLbl = Math.Max(valLbl, W(Fmt.Signed(r.Delta, u), fnt) + S(8));
            }
            valLbl = Math.Min(valLbl, S(110));
            float x0 = R.Left + labelW + colGap;
            float x3 = R.Right - commentW;
            float pinsLeft = x3 - colGap - pinsW;
            float x2 = pinsLeft - colGap; // Ende ΔPL-Bereich
            float w2 = x2 - x0;
            double denom = maxVal + maxDp + maxDn;
            float s = denom > 0 ? (float)((w2 - 3 * valLbl - colGap) / denom) : 0;
            if (s < 0) s = 0;
            float barsLeft = x0;
            float barsMax = (float)(maxVal * s);
            float deltaLeft = barsLeft + barsMax + valLbl + colGap;
            float deltaAxis = deltaLeft + valLbl + (float)(maxDn * s);

            float pinsAvail = pinsW - 2 * S(44);
            double ptot = pPos + pNeg;
            float pinsAxis = pinsLeft + S(44) + (ptot > 0 ? (float)(pinsAvail * pNeg / ptot) : pinsAvail / 2);
            double ps = ptot > 0 ? pinsAvail / ptot : 0;

            // Kopf
            var fh = F(12, true);
            float hy = R.Top + headerH / 2;
            Text(an.UpTo > 0 ? Fmt.Range(1, an.UpTo) : "", F(12), Grey, R.Left, hy, StringAlignment.Near, StringAlignment.Center);
            // Legende AC / PL
            float lx = barsLeft;
            Fill(AcColor, new RectangleF(lx, hy - S(5), S(14), S(10)));
            Text("AC", fh, Ink, lx + S(18), hy, StringAlignment.Near, StringAlignment.Center);
            lx += S(18) + W("AC", fh) + S(12);
            using (var p = new Pen(PlColor, S(1.3f))) g.DrawRectangle(p, lx, hy - S(5), S(14), S(10));
            Text("PL", fh, Ink, lx + S(18), hy, StringAlignment.Near, StringAlignment.Center);
            Text("ΔPL", fh, Ink, deltaAxis, hy, StringAlignment.Center, StringAlignment.Center);
            Text("ΔPL%", fh, Ink, pinsAxis, hy, StringAlignment.Center, StringAlignment.Center);
            Text("Kommentar", fh, Ink, x3 + S(4), hy, StringAlignment.Near, StringAlignment.Center);
            Line(LightLine, S(1), R.Left, R.Top + headerH, R.Right, R.Top + headerH);

            float y = R.Top + headerH + S(4);
            var drawList = new List<RowItem>(pageRows);
            if (total != null) drawList.Add(total);
            float axisTop = y, axisBottom = y + rh * drawList.Count + S(6);
            Line(AcColor, S(1), deltaAxis, axisTop, deltaAxis, axisBottom);
            Line(AcColor, S(1), pinsAxis, axisTop, pinsAxis, axisBottom);

            var fl = F(12.5f);
            var flb = F(12.5f, true);
            var fv = F(11.5f);
            var fvb = F(11.5f, true);
            foreach (var r in drawList)
            {
                if (r.IsTotal)
                {
                    y += S(6);
                    Line(Ink, S(1.4f), R.Left, y - S(3), x2, y - S(3));
                }
                float yc = y + rh / 2;
                var rowRect = RectangleF.FromLTRB(R.Left, y, R.Right, y + rh);
                if (o.Interactive && r.Object != null && o.SelObject == r.Object && o.SelMonth == r.Month)
                    Fill(HighlightBg, rowRect);
                bool bold = r.IsTotal || r.Bold;
                TextBox(r.Label, bold ? flb : fl, r.IsRest ? Grey : Ink, RectangleF.FromLTRB(R.Left, y, R.Left + labelW, y + rh), StringAlignment.Near, StringAlignment.Center);

                // AC/PL-Balken
                float bh = Math.Min(rh * 0.52f, S(18));
                float poff = bh * 0.28f;
                float maxLen = barsMax;
                bool broken = false;
                float Len(double v) { float l = (float)(Math.Max(0, v) * s); if (l > maxLen + S(1)) { broken = true; return maxLen; } return l; }
                float lpl = Len(r.Pl), lac = r.HasAc ? Len(r.Ac) : 0;
                using (var plPen = new Pen(PlColor, S(1.3f)))
                {
                    if (r.HasAc)
                    {
                        var rp = new RectangleF(barsLeft, yc - bh / 2 - poff, lpl, bh);
                        if (lpl > 0) { Fill(Color.White, rp); g.DrawRectangle(plPen, rp.X, rp.Y, rp.Width, rp.Height); }
                        var ra = new RectangleF(barsLeft, yc - bh / 2 + poff * 0.4f, lac, bh);
                        Fill(r.IsRest ? Color.FromArgb(150, 150, 154) : AcColor, ra);
                        if (broken) DrawBreak(barsLeft + maxLen - S(10), yc, bh);
                        Text(Fmt.Num(r.Ac, u), bold ? fvb : fv, Ink, barsLeft + Math.Max(lac, lpl) + S(5), yc, StringAlignment.Near, StringAlignment.Center);
                    }
                    else
                    {
                        var rp = new RectangleF(barsLeft, yc - bh / 2, lpl, bh);
                        if (lpl > 0) { Fill(Color.White, rp); g.DrawRectangle(plPen, rp.X, rp.Y, rp.Width, rp.Height); }
                        if (broken) DrawBreak(barsLeft + maxLen - S(10), yc, bh);
                        Text(r.HasPl ? Fmt.Num(r.Pl, u) + " (PL)" : "–", fv, Grey, barsLeft + lpl + S(5), yc, StringAlignment.Near, StringAlignment.Center);
                    }
                }

                // ΔPL-Balken und ΔPL%-Nadeln
                if (r.HasAc)
                {
                    double d = r.Delta;
                    float len = (float)(d * s);
                    float maxPos = x2 - deltaAxis - valLbl, maxNeg = deltaAxis - deltaLeft - valLbl * 0.2f;
                    bool br = false;
                    if (len > maxPos + S(1)) { len = maxPos; br = true; }
                    if (-len > maxNeg + S(1)) { len = -maxNeg; br = true; }
                    var rect = Norm(deltaAxis, yc - bh / 2, deltaAxis + len, yc + bh / 2);
                    Fill(DeltaColor(d), rect);
                    if (br) DrawBreak(len > 0 ? rect.Right - S(10) : rect.Left + S(4), yc, bh);
                    var lbl = Fmt.Signed(d, u);
                    if (len >= 0) Text(lbl, bold ? fvb : fv, Ink, rect.Right + S(4), yc, StringAlignment.Near, StringAlignment.Center);
                    else Text(lbl, bold ? fvb : fv, Ink, rect.Left - S(4), yc, StringAlignment.Far, StringAlignment.Center);

                    var p = r.Pct;
                    if (p.HasValue)
                    {
                        float pl = (float)(p.Value * ps);
                        var col = PctColor(p);
                        using (var pen = new Pen(col, S(2.2f))) g.DrawLine(pen, pinsAxis, yc, pinsAxis + pl, yc);
                        float hs = S(3.6f);
                        using (var b = new SolidBrush(col)) g.FillEllipse(b, pinsAxis + pl - hs, yc - hs, 2 * hs, 2 * hs);
                        var pt = Fmt.Pct(p);
                        if (pl >= 0) Text(pt, bold ? fvb : fv, Ink, pinsAxis + pl + S(6), yc, StringAlignment.Near, StringAlignment.Center);
                        else Text(pt, bold ? fvb : fv, Ink, pinsAxis + pl - S(6), yc, StringAlignment.Far, StringAlignment.Center);
                    }
                }

                // Kommentarspalte
                if (r.Object != null)
                {
                    var c = ds.FindComment(r.Object, o.Year, r.Month);
                    if (c != null)
                    {
                        using (var cb = new SolidBrush(Ink))
                        using (var csf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit })
                            g.DrawString(c.Text.Replace("\n", " · "), F(11.5f), cb, RectangleF.FromLTRB(x3 + S(26), y + S(1), R.Right, y + rh - S(1)), csf);
                        markerRequests.Add((c, new PointF(x3 + S(12), yc)));
                    }
                    res.Points.Add(new HitPoint { Rect = rowRect, Object = r.Object, Month = r.Month, Label = r.Label });
                }
                y += rh;
            }

            // Seiten
            if (pages > 1)
            {
                var ft = F(12);
                string pt = $"Seite {page + 1} von {pages}";
                float py = R.Top - S(2);
                float tw = W(pt, ft);
                float px = R.Right - tw;
                if (o.Interactive)
                {
                    res.PrevPage = new RectangleF(px - S(52), py - S(18), S(22), S(22));
                    res.NextPage = new RectangleF(px - S(26), py - S(18), S(22), S(22));
                    Text("‹", F(16, true), page > 0 ? Ink : LightLine, res.PrevPage.Left + S(11), res.PrevPage.Top + S(11), StringAlignment.Center, StringAlignment.Center);
                    Text("›", F(16, true), page < pages - 1 ? Ink : LightLine, res.NextPage.Left + S(11), res.NextPage.Top + S(11), StringAlignment.Center, StringAlignment.Center);
                }
                Text(pt, ft, Grey, R.Right, py - S(7), StringAlignment.Far, StringAlignment.Center);
            }
        }

        /// <summary>Bruchkennzeichen für abgeschnittene Balken.</summary>
        private void DrawBreak(float x, float yc, float h)
        {
            using var p = new Pen(Color.White, S(2.5f));
            g.DrawLine(p, x, yc + h / 2 + S(2), x + S(4), yc - h / 2 - S(2));
            g.DrawLine(p, x + S(5), yc + h / 2 + S(2), x + S(9), yc - h / 2 - S(2));
        }
    }
}
