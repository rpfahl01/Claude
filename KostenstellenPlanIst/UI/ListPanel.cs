using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PlanIst.UI
{
    /// <summary>Schlichte, selbst gezeichnete Liste mit Spalten und eigener Bildlaufleiste.</summary>
    public sealed class ListPanel : FlatControl
    {
        public sealed class Column
        {
            public string Title;
            public float Width;       // logische Pixel; 0 = Rest
            public bool Right;
        }

        public readonly List<Column> Columns = new List<Column>();
        private List<string[]> rows = new List<string[]>();
        private List<Color?> rowColors = new List<Color?>();
        private int scroll;
        private int selected = -1;
        public bool Selectable;
        public event EventHandler SelectedIndexChanged;
        public event EventHandler ItemActivated;
        public string EmptyText = "Keine Einträge";
        private bool dragThumb;
        private int dragStartY, dragStartScroll;

        public ListPanel()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Color.White;
        }

        public void SetRows(IEnumerable<string[]> r, IEnumerable<Color?> colors = null)
        {
            rows = r.ToList();
            rowColors = colors?.ToList() ?? rows.Select(_ => (Color?)null).ToList();
            scroll = 0;
            if (selected >= rows.Count) selected = rows.Count - 1;
            Invalidate();
        }

        public int SelectedIndex
        {
            get => selected;
            set
            {
                value = Math.Max(-1, Math.Min(rows.Count - 1, value));
                if (value == selected) return;
                selected = value;
                EnsureVisible(selected);
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private int RowH => S(24);
        private int HeadH => Columns.Any(c => !string.IsNullOrEmpty(c.Title)) ? S(26) : 0;
        private int VisibleRows => Math.Max(1, (Height - HeadH - 2) / RowH);
        private int MaxScroll => Math.Max(0, rows.Count - VisibleRows);

        private void EnsureVisible(int i)
        {
            if (i < 0) return;
            if (i < scroll) scroll = i;
            if (i >= scroll + VisibleRows) scroll = i - VisibleRows + 1;
            scroll = Math.Max(0, Math.Min(MaxScroll, scroll));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            scroll = Math.Max(0, Math.Min(MaxScroll, scroll - Math.Sign(e.Delta) * 3));
            Invalidate();
            base.OnMouseWheel(e);
        }

        private Rectangle ThumbRect()
        {
            if (MaxScroll <= 0) return Rectangle.Empty;
            int trackTop = HeadH + S(2), trackH = Height - trackTop - S(2);
            int th = Math.Max(S(24), trackH * VisibleRows / Math.Max(1, rows.Count));
            int ty = trackTop + (trackH - th) * scroll / MaxScroll;
            return new Rectangle(Width - S(9), ty, S(6), th);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            var tr = ThumbRect();
            if (!tr.IsEmpty && e.X >= Width - S(12))
            {
                dragThumb = true; dragStartY = e.Y; dragStartScroll = scroll; Capture = true;
                return;
            }
            if (!Selectable) return;
            int i = scroll + (e.Y - HeadH - 1) / RowH;
            if (e.Y > HeadH && i >= 0 && i < rows.Count) SelectedIndex = i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragThumb) return;
            var tr = ThumbRect();
            int trackH = Height - HeadH - S(4) - tr.Height;
            if (trackH <= 0) return;
            scroll = Math.Max(0, Math.Min(MaxScroll, dragStartScroll + (e.Y - dragStartY) * MaxScroll / trackH));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragThumb = false; Capture = false; }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (Selectable && selected >= 0) ItemActivated?.Invoke(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || k == Keys.PageUp || k == Keys.PageDown || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Up: if (Selectable) SelectedIndex = Math.Max(0, selected - 1); else { scroll = Math.Max(0, scroll - 1); Invalidate(); } break;
                case Keys.Down: if (Selectable) SelectedIndex = selected + 1; else { scroll = Math.Min(MaxScroll, scroll + 1); Invalidate(); } break;
                case Keys.PageUp: scroll = Math.Max(0, scroll - VisibleRows); Invalidate(); break;
                case Keys.PageDown: scroll = Math.Min(MaxScroll, scroll + VisibleRows); Invalidate(); break;
                case Keys.Enter: if (Selectable && selected >= 0) ItemActivated?.Invoke(this, EventArgs.Empty); break;
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private int[] ColumnX(int width)
        {
            int fixedSum = Columns.Where(c => c.Width > 0).Sum(c => S(c.Width));
            int restCount = Columns.Count(c => c.Width <= 0);
            int rest = restCount > 0 ? Math.Max(S(40), (width - fixedSum) / restCount) : 0;
            var xs = new int[Columns.Count + 1];
            int x = S(10);
            for (int i = 0; i < Columns.Count; i++) { xs[i] = x; x += Columns[i].Width > 0 ? S(Columns[i].Width) : rest; }
            xs[Columns.Count] = x;
            return xs;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            Theme.HQ(g);
            var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, Color.White, outer, Sf(6));
            Theme.DrawRound(g, Focused && Selectable ? Theme.Accent : Theme.ControlBorder, outer, Sf(6));
            var clip = new Region(Theme.Round(new RectangleF(1, 1, Width - 2, Height - 2), Sf(6)));
            g.Clip = clip;
            var xs = ColumnX(Width - S(24));
            var f = Theme.UiFont(this, 12.5f);
            var fb = Theme.UiFont(this, 12, FontStyle.Bold);
            if (HeadH > 0)
            {
                using (var b = new SolidBrush(Color.FromArgb(246, 246, 248))) g.FillRectangle(b, 0, 0, Width, HeadH);
                for (int c = 0; c < Columns.Count; c++)
                    Theme.DrawText(g, Columns[c].Title, fb, Theme.SecondaryText, new Rectangle(xs[c], 0, xs[c + 1] - xs[c] - S(8), HeadH),
                        TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | (Columns[c].Right ? TextFormatFlags.Right : TextFormatFlags.Left));
                using var p = new Pen(Theme.Separator);
                g.DrawLine(p, 0, HeadH, Width, HeadH);
            }
            if (rows.Count == 0)
            {
                Theme.DrawText(g, EmptyText, f, Theme.Tertiary, new Rectangle(0, HeadH, Width, Height - HeadH), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            for (int i = scroll; i < rows.Count && i < scroll + VisibleRows + 1; i++)
            {
                int y = HeadH + 1 + (i - scroll) * RowH;
                var rr = new Rectangle(1, y, Width - 2, RowH);
                bool sel = Selectable && i == selected;
                if (sel) Theme.FillRound(g, Focused ? Theme.Accent : Theme.SelectionInactive, new RectangleF(S(4), y + 1, Width - S(8) - (MaxScroll > 0 ? S(10) : 0), RowH - 2), Sf(5));
                else if (i % 2 == 1) using (var b = new SolidBrush(Color.FromArgb(249, 249, 251))) g.FillRectangle(b, rr);
                var row = rows[i];
                var col = sel && Focused ? Color.White : rowColors[i] ?? Theme.Text;
                for (int c = 0; c < Columns.Count && c < row.Length; c++)
                    Theme.DrawText(g, row[c], f, col, new Rectangle(xs[c], y, xs[c + 1] - xs[c] - S(8), RowH),
                        TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | (Columns[c].Right ? TextFormatFlags.Right : TextFormatFlags.Left));
            }
            var tr = ThumbRect();
            if (!tr.IsEmpty) Theme.FillRound(g, Color.FromArgb(170, 170, 176), tr, Sf(3));
            g.ResetClip();
            clip.Dispose();
        }
    }
}
