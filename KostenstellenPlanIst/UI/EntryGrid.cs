using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using PlanIst.Model;

namespace PlanIst.UI
{
    /// <summary>
    /// Erfassungstabelle: 12 Monate + Jahressumme, Zeilen Plan und Ist (eingebbar),
    /// dazu ΔPL und Ist Vorjahr (nur Anzeige). Eingabe direkt in den Zellen, Entf löscht.
    /// </summary>
    public sealed class EntryGrid : FlatControl
    {
        public double?[] Plan = new double?[13], Ist = new double?[13], PyIst = new double?[13];
        public bool Editable = true;
        public bool Costs = true;
        public int Year;

        /// <summary>Änderungen: (Zeile 0=Plan/1=Ist, Monat, Wert).</summary>
        public event Action<List<(int row, int month, double? value)>> ValuesEdited;

        private static readonly string[] RowNames = { "Plan", "Ist", "ΔPL", "ΔPL %", "Ist Vorjahr" };
        private const int EditRows = 2;
        private int curR, curC = 1, ancR, ancC = 1; // Spalten 1..12
        private readonly TextBox editor;
        private bool editing, mouseSelecting;

        public EntryGrid()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Color.White;
            editor = new TextBox { BorderStyle = BorderStyle.None, Visible = false, TextAlign = HorizontalAlignment.Right, AcceptsTab = true };
            editor.KeyDown += EditorKeyDown;
            editor.LostFocus += (s, e) => { if (editing) CommitEdit(); };
            Controls.Add(editor);
        }

        public void SetData(double?[] plan, double?[] ist, double?[] pyIst, bool editable, int year)
        {
            if (editing) CancelEdit();
            Plan = plan; Ist = ist; PyIst = pyIst; Editable = editable; Year = year;
            Invalidate();
        }

        // ------------------------------------------------------------ Geometrie

        private int HeadH => S(34);
        private int RowH => S(38);
        private int LabelW => S(88);
        private int YearW => Math.Max(S(92), (Width - LabelW) / 12);
        private float MonthW => (Width - LabelW - YearW - S(1)) / 12f;
        private int TableH => HeadH + RowNames.Length * RowH;

        private Rectangle CellRect(int r, int c)
        {
            int y = HeadH + r * RowH;
            if (c == 0) return new Rectangle(0, y, LabelW, RowH);
            if (c == 13) return new Rectangle(Width - YearW - 1, y, YearW, RowH);
            int x0 = LabelW + (int)Math.Round((c - 1) * MonthW), x1 = LabelW + (int)Math.Round(c * MonthW);
            return new Rectangle(x0, y, x1 - x0, RowH);
        }

        private bool HitCell(Point p, out int r, out int c)
        {
            r = -1; c = -1;
            if (p.Y < HeadH || p.Y >= TableH) return false;
            r = (p.Y - HeadH) / RowH;
            if (p.X < LabelW) { c = 0; return true; }
            if (p.X >= Width - YearW - 1) { c = 13; return true; }
            c = Math.Min(12, 1 + (int)((p.X - LabelW) / MonthW));
            return true;
        }

        private double?[] RowValues(int r) => r == 0 ? Plan : r == 1 ? Ist : null;

        private double? Value(int r, int m)
        {
            switch (r)
            {
                case 0: return m == 13 ? Sum(Plan) : Plan[m];
                case 1: return m == 13 ? Sum(Ist) : Ist[m];
                case 2:
                    if (m == 13) { if (!Ist.Skip(1).Any(v => v.HasValue)) return null; return DeltaYearToDate(); }
                    return Ist[m].HasValue ? Ist[m].Value - (Plan[m] ?? 0) : (double?)null;
                case 4: return m == 13 ? Sum(PyIst) : PyIst[m];
            }
            return null;
        }

        private double? DeltaYearToDate()
        {
            double d = 0;
            for (int m = 1; m <= 12; m++) if (Ist[m].HasValue) d += Ist[m].Value - (Plan[m] ?? 0);
            return d;
        }

        private double? PctValue(int m)
        {
            if (m == 13)
            {
                double p = 0, d = 0; bool any = false;
                for (int i = 1; i <= 12; i++) if (Ist[i].HasValue) { any = true; p += Plan[i] ?? 0; d += Ist[i].Value - (Plan[i] ?? 0); }
                return any ? Analysis.Pct(d, p) : null;
            }
            if (!Ist[m].HasValue) return null;
            return Analysis.Pct(Ist[m].Value - (Plan[m] ?? 0), Plan[m] ?? 0);
        }

        private static double? Sum(double?[] a) => a.Skip(1).Any(v => v.HasValue) ? a.Skip(1).Sum(v => v ?? 0) : (double?)null;

        // ------------------------------------------------------------ Zeichnen

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.White);
            var f = Theme.UiFont(this, 12.5f);
            var fb = Theme.UiFont(this, 12.5f, FontStyle.Bold);
            var fh = Theme.UiFont(this, 12.5f, FontStyle.Bold);
            using var line = new Pen(Theme.GridLine);
            using var strong = new Pen(Color.FromArgb(200, 200, 206));

            // Kopf
            for (int c = 1; c <= 13; c++)
            {
                var r = new Rectangle(CellRect(0, c).X, 0, CellRect(0, c).Width, HeadH);
                if (c == 13) using (var b = new SolidBrush(Color.FromArgb(244, 244, 246))) g.FillRectangle(b, r);
                Theme.DrawText(g, c == 13 ? "Jahr " + Year : Fmt.MonthShort[c], fh, Theme.SecondaryText, new Rectangle(r.X, r.Y, r.Width - S(8), r.Height),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            g.DrawLine(strong, 0, HeadH - 1, Width, HeadH - 1);

            // Auswahlbereich
            int r0 = Math.Min(curR, ancR), r1 = Math.Max(curR, ancR), c0 = Math.Min(curC, ancC), c1 = Math.Max(curC, ancC);

            for (int r = 0; r < RowNames.Length; r++)
            {
                bool ro = r >= EditRows || !Editable;
                for (int c = 0; c <= 13; c++)
                {
                    var rc = CellRect(r, c);
                    if (c == 13) using (var b = new SolidBrush(Color.FromArgb(244, 244, 246))) g.FillRectangle(b, rc);
                    else if (c > 0 && ro) using (var b = new SolidBrush(Theme.ReadOnlyCell)) g.FillRectangle(b, rc);
                    if (Focused && Editable && r >= r0 && r <= r1 && c >= c0 && c <= c1 && c >= 1 && c <= 12 && r < EditRows)
                        using (var b = new SolidBrush(Theme.AccentSoft)) g.FillRectangle(b, rc);
                    if (c == 0)
                    {
                        Theme.DrawText(g, RowNames[r], r < EditRows ? fb : f, r < EditRows ? Theme.Text : Theme.SecondaryText, new Rectangle(rc.X + S(10), rc.Y, rc.Width - S(10), rc.Height),
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                        continue;
                    }
                    string text; Color col = r < EditRows ? Theme.Text : Theme.SecondaryText;
                    if (r == 3)
                    {
                        var p = PctValue(c);
                        text = p.HasValue ? Fmt.Pct(p) + " %" : "";
                        if (p.HasValue) col = Fmt.IsZeroPct(p) ? Theme.SecondaryText : ((Costs ? p < 0 : p > 0) ? Report.ReportRenderer.Good : Report.ReportRenderer.Bad);
                    }
                    else
                    {
                        var v = Value(r, c);
                        if (r == 2)
                        {
                            text = v.HasValue ? (Math.Abs(v.Value) < 0.005 ? Fmt.Euro(0) : (v > 0 ? "+" : "") + Fmt.Euro(v)) : "";
                            if (v.HasValue) col = Math.Abs(v.Value) < 0.5 ? Theme.SecondaryText : ((Costs ? v < 0 : v > 0) ? Report.ReportRenderer.Good : Report.ReportRenderer.Bad);
                        }
                        else text = Fmt.Euro(v);
                    }
                    var cf = c == 13 && r < EditRows ? fb : f;
                    // Messen und Zeichnen beide ohne Innenabstand
                    int inset = S(11), avail = rc.Width - S(2) - inset;
                    if (text != "" && Theme.Measure(text, cf).Width > avail)
                    {
                        // wenig Platz: Rand verkleinern, dann kleinere Schrift, erst zuletzt ganze Euro bzw. Prozent ohne Einheit
                        inset = S(3); avail = rc.Width - S(2) - inset;
                        var normal = cf;
                        for (float px = 12; px >= 10 && Theme.Measure(text, cf).Width > avail; px -= 0.5f) cf = Theme.UiFont(this, px);
                        if (Theme.Measure(text, cf).Width > avail)
                        {
                            if (r == 3) text = Fmt.Pct(PctValue(c));
                            else
                            {
                                var v0 = Value(r, c).Value;
                                var w = Math.Round(Math.Abs(v0), MidpointRounding.AwayFromZero);
                                text = (w == 0 ? "" : v0 < 0 ? Fmt.Minus : r == 2 ? "+" : "") + w.ToString("N0", Fmt.De);
                            }
                            cf = normal;
                            for (float px = 12; px >= 9 && Theme.Measure(text, cf).Width > avail; px -= 0.5f) cf = Theme.UiFont(this, px);
                        }
                    }
                    Theme.DrawText(g, text, cf, col, new Rectangle(rc.X + S(2), rc.Y, avail, rc.Height),
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                }
                int y = HeadH + (r + 1) * RowH - 1;
                g.DrawLine(r == EditRows - 1 ? strong : line, 0, y, Width, y);
            }
            // senkrechte Linien
            for (int c = 1; c <= 13; c++)
            {
                var rc = CellRect(0, c);
                g.DrawLine(c == 13 ? strong : line, rc.X, 0, rc.X, TableH - 1);
            }
            // aktuelle Zelle
            if (Editable && Focused && curR < EditRows)
            {
                var rc = CellRect(curR, curC);
                Theme.HQ(g);
                using var p = new Pen(Theme.Accent, Sf(2));
                g.DrawRectangle(p, rc.X + Sf(1), rc.Y + Sf(1), rc.Width - Sf(2.5f), rc.Height - Sf(2.5f));
            }
            // Hinweis zum Zeitraum der Jahresabweichung unter der Jahresspalte
            int lastIst = 0;
            for (int m = 12; m >= 1; m--) if (Ist[m].HasValue) { lastIst = m; break; }
            if (lastIst > 0 && lastIst < 12)
            {
                var yc = CellRect(0, 13);
                Theme.DrawText(g, "Δ " + Fmt.Range(1, lastIst), Theme.UiFont(this, 11.5f), Theme.SecondaryText, new Rectangle(yc.X, TableH + S(10), yc.Width - S(8), S(22)),
                    TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.SingleLine);
            }
            int hintW = Width - S(24) - (lastIst > 0 && lastIst < 12 ? CellRect(0, 13).Width : 0);
            if (!Editable)
                Theme.DrawText(g, "Summe der Auswahl – zur Eingabe links eine Kostenstelle wählen.", Theme.UiFont(this, 12.5f), Theme.SecondaryText,
                    new Rectangle(S(12), TableH + S(10), hintW, S(22)), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
            else
                Theme.DrawText(g, "Eingabe direkt in den Zellen · Enter/Tab übernimmt · Entf löscht · Strg+C / Strg+V kopiert und fügt ein (auch aus Excel)",
                    Theme.UiFont(this, 12), Theme.Tertiary, new Rectangle(S(12), TableH + S(10), hintW, S(22)), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        }

        public int PreferredHeight => TableH + S(40);

        // ------------------------------------------------------------ Bedienung

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (editing) CommitEdit();
            Focus();
            if (!Editable || !HitCell(e.Location, out var r, out var c) || r >= EditRows || c < 1 || c > 12) return;
            curR = r; curC = c;
            if ((ModifierKeys & Keys.Shift) == 0) { ancR = r; ancC = c; }
            mouseSelecting = e.Button == MouseButtons.Left;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!mouseSelecting || e.Button != MouseButtons.Left) return;
            if (HitCell(e.Location, out var r, out var c) && r < EditRows && c >= 1 && c <= 12 && (r != curR || c != curC))
            {
                curR = r; curC = c; Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); mouseSelecting = false; }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (Editable && HitCell(e.Location, out var r, out var c) && r < EditRows && c >= 1 && c <= 12) BeginEdit(null);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override bool IsInputKey(Keys k)
        {
            var kc = k & Keys.KeyCode;
            if (kc == Keys.Up || kc == Keys.Down || kc == Keys.Left || kc == Keys.Right || kc == Keys.Enter || kc == Keys.Tab) return true;
            return base.IsInputKey(k);
        }

        private void MoveCell(int dr, int dc, bool extend, bool wrap = false)
        {
            int r = curR + dr, c = curC + dc;
            if (wrap)
            {
                if (c > 12) { c = 1; r++; }
                if (c < 1) { c = 12; r--; }
                if (r >= EditRows) { r = 0; c = Math.Min(12, c + (dr > 0 ? 1 : 0)); }
                if (r < 0) r = EditRows - 1;
            }
            curR = Math.Clamp(r, 0, EditRows - 1);
            curC = Math.Clamp(c, 1, 12);
            if (!extend) { ancR = curR; ancC = curC; }
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Editable || e.Handled) return;
            bool sh = e.Shift;
            switch (e.KeyCode)
            {
                case Keys.Up: MoveCell(-1, 0, sh); e.Handled = true; break;
                case Keys.Down: MoveCell(1, 0, sh); e.Handled = true; break;
                case Keys.Left: MoveCell(0, -1, sh); e.Handled = true; break;
                case Keys.Right: MoveCell(0, 1, sh); e.Handled = true; break;
                case Keys.Home: curC = 1; if (!sh) { ancC = 1; ancR = curR; } Invalidate(); e.Handled = true; break;
                case Keys.End: curC = 12; if (!sh) { ancC = 12; ancR = curR; } Invalidate(); e.Handled = true; break;
                case Keys.Tab: MoveCell(0, sh ? -1 : 1, false, true); e.Handled = true; break;
                case Keys.Enter: if (sh) MoveCell(-1, 0, false); else { if (curR == EditRows - 1) { curR = 0; curC = Math.Min(12, curC + 1); ancR = curR; ancC = curC; Invalidate(); } else MoveCell(1, 0, false); } e.Handled = true; break;
                case Keys.F2: BeginEdit(null); e.Handled = true; break;
                case Keys.Delete: ClearSelection(); e.Handled = true; break;
                case Keys.Back: BeginEdit(""); e.Handled = true; break;
                case Keys.C when e.Control: CopySelection(); e.Handled = true; break;
                case Keys.V when e.Control: Paste(); e.Handled = true; break;
                case Keys.A when e.Control: ancR = 0; ancC = 1; curR = EditRows - 1; curC = 12; Invalidate(); e.Handled = true; break;
            }
            if (e.Handled) e.SuppressKeyPress = true;
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!Editable || editing) return;
            char ch = e.KeyChar;
            if (char.IsDigit(ch) || ch == '-' || ch == ',' || ch == '.' || ch == '+' || ch == '−')
            {
                BeginEdit(ch.ToString());
                e.Handled = true;
            }
        }

        private void BeginEdit(string initial)
        {
            if (!Editable || curR >= EditRows) return;
            ancR = curR; ancC = curC;
            var rc = CellRect(curR, curC);
            editor.Font = Theme.UiFont(this, 13.5f);
            int h = editor.PreferredHeight;
            editor.Bounds = new Rectangle(rc.X + S(5), rc.Y + (rc.Height - h) / 2, rc.Width - S(12), h);
            editor.Text = initial ?? EditText(RowValues(curR)[curC]);
            editor.Visible = true;
            editing = true;
            editor.Focus();
            if (initial == null) editor.SelectAll(); else editor.SelectionStart = editor.TextLength;
            Invalidate();
        }

        private static string EditText(double? v)
        {
            if (!v.HasValue) return "";
            var d = v.Value;
            return Math.Abs(d - Math.Round(d)) < 0.005 ? Math.Round(d).ToString("0", Fmt.De) : d.ToString("0.##", Fmt.De);
        }

        private void EditorKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    if (CommitEdit()) { Focus(); if (e.Shift) MoveCell(-1, 0, false); else if (curR == EditRows - 1) { curR = 0; curC = Math.Min(12, curC + 1); ancR = curR; ancC = curC; } else MoveCell(1, 0, false); }
                    e.Handled = e.SuppressKeyPress = true; break;
                case Keys.Tab:
                    if (CommitEdit()) { Focus(); MoveCell(0, e.Shift ? -1 : 1, false, true); }
                    e.Handled = e.SuppressKeyPress = true; break;
                case Keys.Escape:
                    CancelEdit(); Focus();
                    e.Handled = e.SuppressKeyPress = true; break;
                case Keys.Up:
                case Keys.Down:
                    if (CommitEdit()) { Focus(); MoveCell(e.KeyCode == Keys.Up ? -1 : 1, 0, false); }
                    e.Handled = e.SuppressKeyPress = true; break;
            }
        }

        private bool CommitEdit()
        {
            if (!editing) return true;
            var t = editor.Text.Trim();
            double? v = null;
            if (t != "")
            {
                if (!Fmt.TryParseNumber(t, out var d))
                {
                    editor.BackColor = Color.FromArgb(255, 235, 235);
                    return false;
                }
                v = Math.Round(d, 2);
            }
            editor.BackColor = Color.White;
            editing = false;
            editor.Visible = false;
            var old = RowValues(curR)[curC];
            if (old != v) Emit(new List<(int, int, double?)> { (curR, curC, v) });
            Invalidate();
            return true;
        }

        private void CancelEdit()
        {
            editing = false;
            editor.BackColor = Color.White;
            editor.Visible = false;
            Invalidate();
        }

        private void Emit(List<(int, int, double?)> changes)
        {
            foreach (var (r, c, v) in changes) RowValues(r)[c] = v;
            ValuesEdited?.Invoke(changes);
        }

        private void ClearSelection()
        {
            int r0 = Math.Min(curR, ancR), r1 = Math.Max(curR, ancR), c0 = Math.Min(curC, ancC), c1 = Math.Max(curC, ancC);
            var ch = new List<(int, int, double?)>();
            for (int r = r0; r <= r1; r++) for (int c = c0; c <= c1; c++) if (RowValues(r)[c].HasValue) ch.Add((r, c, null));
            if (ch.Count > 0) Emit(ch);
            Invalidate();
        }

        private void CopySelection()
        {
            int r0 = Math.Min(curR, ancR), r1 = Math.Max(curR, ancR), c0 = Math.Min(curC, ancC), c1 = Math.Max(curC, ancC);
            var sb = new StringBuilder();
            for (int r = r0; r <= r1; r++)
            {
                sb.Append(string.Join("\t", Enumerable.Range(c0, c1 - c0 + 1).Select(c => EditText(RowValues(r)[c]))));
                sb.Append("\r\n");
            }
            try { Clipboard.SetText(sb.ToString()); } catch { }
        }

        private void Paste()
        {
            string text;
            try { text = Clipboard.GetText(); } catch { return; }
            if (string.IsNullOrEmpty(text)) return;
            var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            int r0 = Math.Min(curR, ancR), c0 = Math.Min(curC, ancC);
            var ch = new List<(int, int, double?)>();
            for (int i = 0; i < lines.Length && r0 + i < EditRows; i++)
            {
                var cells = lines[i].Split('\t');
                for (int j = 0; j < cells.Length && c0 + j <= 12; j++)
                {
                    var t = cells[j].Trim();
                    double? v = null;
                    if (t != "") { if (!Fmt.TryParseNumber(t, out var d)) continue; v = Math.Round(d, 2); }
                    if (RowValues(r0 + i)[c0 + j] != v) ch.Add((r0 + i, c0 + j, v));
                }
            }
            if (ch.Count > 0) Emit(ch);
            Invalidate();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); if (editing) CancelEdit(); }
    }
}
