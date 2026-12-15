using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using PlanIst.Model;

namespace PlanIst.UI
{
    /// <summary>Seitenleiste „Kostenstellen“: Alle, Gruppen (einklappbar, mit Anzahl), Kostenstellen, Ohne Gruppe.</summary>
    public sealed class Sidebar : Control
    {
        public sealed class Entry
        {
            public Selection Sel;
            public string Text;
            public string Count;
            public int Indent;
            public bool IsHeader;
            public bool Collapsed;
        }

        private readonly DataStore ds;
        private readonly List<Entry> entries = new List<Entry>();
        public readonly HashSet<string> Collapsed = new HashSet<string>();
        private Selection selection = Selection.All;
        private int scrollY;
        private int hoverIndex = -1;
        public readonly MacButton AddButton, RemoveButton;
        private readonly ListArea area;

        public event EventHandler SelectionChanged;
        public event EventHandler CollapsedChanged;
        public event Action<Entry, Point> ContextRequested;
        public event Action<Entry> EntryActivated;
        public event EventHandler DeleteRequested;

        public Sidebar(DataStore ds)
        {
            this.ds = ds;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Sidebar;
            area = new ListArea(this);
            Controls.Add(area);
            AddButton = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.Plus, ToolTipText = "Neue Kostenstelle (Strg+N) oder neue Gruppe", TabStop = false };
            RemoveButton = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.Minus, ToolTipText = "Löschen", TabStop = false };
            Controls.Add(AddButton);
            Controls.Add(RemoveButton);
            Rebuild();
        }

        public Selection Selected
        {
            get => selection;
            set
            {
                if (selection == value) return;
                selection = value;
                Expand(value);
                Rebuild();
                EnsureVisible();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void SetSelectionSilently(Selection s)
        {
            selection = s;
            Expand(s);
            Rebuild();
            EnsureVisible();
        }

        private void Expand(Selection s)
        {
            if (s.Kind != SelKind.Cost) return;
            var k = ds.FindCostCenter(s.Key);
            if (k == null) return;
            var key = string.IsNullOrEmpty(k.Group) ? "\u0001U" : k.Group;
            if (Collapsed.Remove(key)) CollapsedChanged?.Invoke(this, EventArgs.Empty);
        }

        public Entry SelectedEntry => entries.FirstOrDefault(e => e.Sel == selection);

        public void Rebuild()
        {
            entries.Clear();
            entries.Add(new Entry { Sel = Selection.All, Text = "Alle Kostenstellen", Count = ds.CostCenters.Count.ToString(), IsHeader = true });
            foreach (var g in ds.Groups)
            {
                var mem = ds.InGroup(g).ToList();
                bool col = Collapsed.Contains(g);
                entries.Add(new Entry { Sel = Selection.Group(g), Text = g, Count = mem.Count.ToString(), IsHeader = true, Collapsed = col });
                if (!col) foreach (var k in mem) entries.Add(new Entry { Sel = Selection.Cost(k.Nr), Text = k.Display, Indent = 1 });
            }
            var un = ds.InGroup("").ToList();
            if (un.Count > 0 || ds.Groups.Count == 0)
            {
                bool col = Collapsed.Contains("\u0001U");
                entries.Add(new Entry { Sel = Selection.Ungrouped, Text = "Ohne Gruppe", Count = un.Count.ToString(), IsHeader = true, Collapsed = col });
                if (!col) foreach (var k in un) entries.Add(new Entry { Sel = Selection.Cost(k.Nr), Text = k.Display, Indent = 1 });
            }
            ClampScroll();
            area.Invalidate();
            RemoveButton.Enabled = selection.Kind == SelKind.Cost || selection.Kind == SelKind.Group;
        }

        private int RowH => Theme.S(this, 28);
        private int Top0 => Theme.S(this, 8);
        private int ContentH => Top0 + entries.Count * RowH + Theme.S(this, 8);

        private void ClampScroll() => scrollY = Math.Max(0, Math.Min(scrollY, Math.Max(0, ContentH - area.Height)));

        private void EnsureVisible()
        {
            int i = entries.FindIndex(e => e.Sel == selection);
            if (i < 0) return;
            int y = Top0 + i * RowH;
            if (y < scrollY) scrollY = y - Theme.S(this, 4);
            if (y + RowH > scrollY + area.Height) scrollY = y + RowH - area.Height + Theme.S(this, 4);
            ClampScroll();
            area.Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (area == null || AddButton == null || RemoveButton == null) return;
            int bar = Theme.S(this, 36);
            area.Bounds = new Rectangle(0, 0, Width, Height - bar);
            int b = Theme.S(this, 28);
            AddButton.Bounds = new Rectangle(Theme.S(this, 8), Height - bar + (bar - b) / 2, b, b);
            RemoveButton.Bounds = new Rectangle(Theme.S(this, 8) + b + Theme.S(this, 2), Height - bar + (bar - b) / 2, b, b);
            ClampScroll();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); Invalidate(true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Sidebar);
            int bar = Theme.S(this, 36);
            using var p = new Pen(Theme.Separator);
            e.Graphics.DrawLine(p, 0, Height - bar, Width, Height - bar);
            e.Graphics.DrawLine(p, Width - 1, 0, Width - 1, Height);
        }

        public void FocusList() => area.Focus();
        public bool ListFocused => area.Focused;

        private void ToggleCollapse(Entry en)
        {
            var key = en.Sel.Kind == SelKind.Ungrouped ? "\u0001U" : en.Sel.Key;
            if (!Collapsed.Remove(key)) Collapsed.Add(key);
            // Ausgewählte Kostenstelle in eingeklappter Gruppe → Gruppe auswählen
            if (selection.Kind == SelKind.Cost)
            {
                var k = ds.FindCostCenter(selection.Key);
                var kg = k == null ? null : string.IsNullOrEmpty(k.Group) ? "\u0001U" : k.Group;
                if (kg == key && Collapsed.Contains(key)) { selection = en.Sel; SelectionChanged?.Invoke(this, EventArgs.Empty); }
            }
            Rebuild();
            CollapsedChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Innere, scrollbare Liste.</summary>
        private sealed class ListArea : FlatControl
        {
            private readonly Sidebar sb;
            public ListArea(Sidebar sb)
            {
                this.sb = sb;
                SetStyle(ControlStyles.Selectable, true);
                TabStop = true;
                BackColor = Theme.Sidebar;
            }

            private int IndexAt(Point p)
            {
                int i = (p.Y + sb.scrollY - sb.Top0) / sb.RowH;
                return p.Y + sb.scrollY >= sb.Top0 && i >= 0 && i < sb.entries.Count ? i : -1;
            }

            private bool InChevron(Point p, Entry en) => en.IsHeader && en.Sel.Kind != SelKind.All && p.X < S(30);

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                sb.scrollY -= e.Delta * sb.RowH * 3 / 120;
                sb.ClampScroll();
                Invalidate();
                base.OnMouseWheel(e);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int i = IndexAt(e.Location);
                if (i != sb.hoverIndex) { sb.hoverIndex = i; Invalidate(); }
                base.OnMouseMove(e);
            }

            protected override void OnMouseLeave(EventArgs e) { sb.hoverIndex = -1; base.OnMouseLeave(e); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Focus();
                int i = IndexAt(e.Location);
                if (i < 0) return;
                var en = sb.entries[i];
                if (e.Button == MouseButtons.Left && InChevron(e.Location, en)) { sb.ToggleCollapse(en); return; }
                sb.Selected = en.Sel;
                if (e.Button == MouseButtons.Right) sb.ContextRequested?.Invoke(sb.SelectedEntry ?? en, PointToScreen(e.Location));
            }

            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                base.OnMouseDoubleClick(e);
                int i = IndexAt(e.Location);
                if (i < 0) return;
                var en = sb.entries[i];
                if (InChevron(e.Location, en)) return;
                if (en.IsHeader && en.Sel.Kind != SelKind.All) sb.ToggleCollapse(en);
                else sb.EntryActivated?.Invoke(en);
            }

            protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(k);

            protected override void OnKeyDown(KeyEventArgs e)
            {
                int i = sb.entries.FindIndex(x => x.Sel == sb.selection);
                switch (e.KeyCode)
                {
                    case Keys.Up: if (i > 0) sb.Selected = sb.entries[i - 1].Sel; e.Handled = true; break;
                    case Keys.Down: if (i < sb.entries.Count - 1) sb.Selected = sb.entries[i + 1].Sel; e.Handled = true; break;
                    case Keys.Home: if (sb.entries.Count > 0) sb.Selected = sb.entries[0].Sel; break;
                    case Keys.End: if (sb.entries.Count > 0) sb.Selected = sb.entries[^1].Sel; break;
                    case Keys.Left:
                        if (i >= 0)
                        {
                            var en = sb.entries[i];
                            if (en.IsHeader && !en.Collapsed && en.Sel.Kind != SelKind.All) sb.ToggleCollapse(en);
                            else if (!en.IsHeader) { for (int j = i - 1; j >= 0; j--) if (sb.entries[j].IsHeader) { sb.Selected = sb.entries[j].Sel; break; } }
                        }
                        e.Handled = true;
                        break;
                    case Keys.Right:
                        if (i >= 0 && sb.entries[i].IsHeader && sb.entries[i].Collapsed) sb.ToggleCollapse(sb.entries[i]);
                        e.Handled = true;
                        break;
                    case Keys.Delete:
                        sb.DeleteRequested?.Invoke(sb, EventArgs.Empty);
                        e.Handled = true;
                        break;
                    case Keys.Enter:
                    case Keys.F2:
                        if (i >= 0) sb.EntryActivated?.Invoke(sb.entries[i]);
                        e.Handled = true;
                        break;
                    case Keys.Apps:
                        if (i >= 0)
                        {
                            int y = sb.Top0 + i * sb.RowH - sb.scrollY + sb.RowH;
                            sb.ContextRequested?.Invoke(sb.entries[i], PointToScreen(new Point(S(30), y)));
                        }
                        e.Handled = true;
                        break;
                }
                base.OnKeyDown(e);
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Theme.Sidebar);
                Theme.HQ(g);
                int rh = sb.RowH;
                var f = Theme.UiFont(this, 13);
                var fh = Theme.UiFont(this, 13, FontStyle.Bold);
                var fc = Theme.UiFont(this, 12);
                for (int i = 0; i < sb.entries.Count; i++)
                {
                    int y = sb.Top0 + i * rh - sb.scrollY;
                    if (y + rh < 0 || y > Height) continue;
                    var en = sb.entries[i];
                    bool sel = en.Sel == sb.selection;
                    var row = new RectangleF(S(8), y + 1, Width - S(16), rh - 2);
                    if (sel) Theme.FillRound(g, Focused ? Theme.Accent : Theme.SelectionInactive, row, Sf(6));
                    else if (i == sb.hoverIndex) Theme.FillRound(g, Color.FromArgb(230, 230, 235), row, Sf(6));
                    var col = sel && Focused ? Color.White : Theme.Text;
                    var sec = sel && Focused ? Color.FromArgb(225, 236, 255) : Theme.SecondaryText;
                    int x = S(14) + en.Indent * S(20);
                    if (en.IsHeader && en.Sel.Kind != SelKind.All)
                    {
                        // Chevron
                        using var p = new Pen(sec, Sf(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                        float cx = S(20), cy = y + rh / 2f, h = Sf(3.5f);
                        if (en.Collapsed) g.DrawLines(p, new[] { new PointF(cx - h * 0.5f, cy - h), new PointF(cx + h * 0.5f, cy), new PointF(cx - h * 0.5f, cy + h) });
                        else g.DrawLines(p, new[] { new PointF(cx - h, cy - h * 0.5f), new PointF(cx, cy + h * 0.5f), new PointF(cx + h, cy - h * 0.5f) });
                        x = S(30);
                    }
                    else if (en.Sel.Kind == SelKind.All)
                    {
                        x = S(14);
                    }
                    int countW = 0;
                    if (en.Count != null)
                    {
                        countW = Theme.Measure(en.Count, fc).Width + S(8);
                        Theme.DrawText(g, en.Count, fc, sec, new Rectangle(Width - S(14) - countW, y, countW, rh), TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                    }
                    Theme.DrawText(g, en.Text, en.IsHeader ? fh : f, col, new Rectangle(x, y, Width - x - S(16) - countW, rh),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
                // Bildlaufleiste
                int ch = sb.ContentH;
                if (ch > Height)
                {
                    int th = Math.Max(S(30), Height * Height / ch);
                    int ty = (Height - th) * sb.scrollY / Math.Max(1, ch - Height);
                    Theme.FillRound(g, Color.FromArgb(120, 120, 128, 140), new RectangleF(Width - S(8), ty + S(2), S(5), th - S(4)), Sf(2.5f));
                }
            }
        }
    }
}
