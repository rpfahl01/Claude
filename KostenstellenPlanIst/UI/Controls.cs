using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace PlanIst.UI
{
    public enum ButtonStyle { Normal, Primary, Toolbar, Danger }
    public enum Glyph { None, Plus, Minus, Sidebar, ChevronLeft, ChevronRight, Import, Export, Comment, Image }

    /// <summary>Button im macOS-Stil.</summary>
    public class MacButton : FlatControl, IButtonControl
    {
        private ButtonStyle style;
        private Glyph glyph;
        private bool isDefault;

        public MacButton()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        [DefaultValue(ButtonStyle.Normal)]
        public ButtonStyle Style { get => style; set { style = value; Invalidate(); } }
        public Glyph Glyph { get => glyph; set { glyph = value; Invalidate(); } }
        public bool Active { get; set; } // für Umschaltknöpfe
        public string ToolTipText { get; set; }
        public DialogResult DialogResult { get; set; }

        public void NotifyDefault(bool value) { isDefault = value; Invalidate(); }
        public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (DialogResult != DialogResult.None && FindForm() is Form f) f.DialogResult = DialogResult;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { PerformClick(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        public int PreferredWidth
        {
            get
            {
                int w = 0;
                if (!string.IsNullOrEmpty(Text)) w += Theme.Measure(Text, BtnFont()).Width;
                if (glyph != Glyph.None) w += S(16) + (string.IsNullOrEmpty(Text) ? 0 : S(6));
                return w + S(style == ButtonStyle.Toolbar ? 18 : 28);
            }
        }

        private Font BtnFont() => Theme.UiFont(this, 13, style == ButtonStyle.Primary || isDefault && style == ButtonStyle.Normal ? FontStyle.Regular : FontStyle.Regular);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HQ(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float rad = Sf(6);
            Color fg = Enabled ? Theme.Text : Theme.Tertiary;
            switch (style)
            {
                case ButtonStyle.Primary:
                {
                    var bg = !Enabled ? Color.FromArgb(160, 196, 245) : pressed ? Color.FromArgb(0, 96, 214) : hover ? Color.FromArgb(25, 132, 255) : Theme.Accent;
                    Theme.FillRound(g, bg, r, rad);
                    fg = Color.White;
                    break;
                }
                case ButtonStyle.Danger:
                {
                    var bg = !Enabled ? Color.FromArgb(240, 170, 165) : pressed ? Color.FromArgb(180, 36, 30) : hover ? Color.FromArgb(230, 60, 50) : Theme.Danger;
                    Theme.FillRound(g, bg, r, rad);
                    fg = Color.White;
                    break;
                }
                case ButtonStyle.Toolbar:
                {
                    if (Active) Theme.FillRound(g, pressed ? Theme.Pressed : Theme.SelectionInactive, r, rad);
                    else if (pressed) Theme.FillRound(g, Theme.Pressed, r, rad);
                    else if (hover && Enabled) Theme.FillRound(g, Theme.Hover, r, rad);
                    break;
                }
                default:
                {
                    // leichter Schatten
                    Theme.FillRound(g, Color.FromArgb(18, 0, 0, 0), new RectangleF(r.X, r.Y + Sf(1), r.Width, r.Height), rad);
                    Theme.FillRound(g, pressed ? Theme.Pressed : hover && Enabled ? Color.FromArgb(250, 250, 252) : Color.White, r, rad);
                    Theme.DrawRound(g, Theme.ControlBorder, r, rad);
                    break;
                }
            }
            if (Focused && ShowFocusCues && style != ButtonStyle.Toolbar)
                Theme.DrawRound(g, Color.FromArgb(120, Theme.Accent), new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), rad, Sf(2));

            var font = BtnFont();
            int textW = string.IsNullOrEmpty(Text) ? 0 : Theme.Measure(Text, font).Width;
            int gw = glyph == Glyph.None ? 0 : S(16);
            int gap = gw > 0 && textW > 0 ? S(6) : 0;
            int total = gw + gap + textW;
            int x = (Width - total) / 2;
            if (gw > 0)
            {
                DrawGlyph(g, glyph, new RectangleF(x, (Height - gw) / 2f, gw, gw), fg, Sc);
                x += gw + gap;
            }
            if (textW > 0)
                Theme.DrawText(g, Text, font, fg, new Rectangle(x, 0, textW + S(4), Height), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        public static void DrawGlyph(Graphics g, Glyph glyph, RectangleF r, Color c, float sc)
        {
            using var p = new Pen(c, 1.6f * sc) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, h = r.Width * 0.36f;
            switch (glyph)
            {
                case Glyph.Plus:
                    g.DrawLine(p, cx - h, cy, cx + h, cy);
                    g.DrawLine(p, cx, cy - h, cx, cy + h);
                    break;
                case Glyph.Minus:
                    g.DrawLine(p, cx - h, cy, cx + h, cy);
                    break;
                case Glyph.Sidebar:
                {
                    var rr = new RectangleF(r.X + 0.5f * sc, r.Y + 2.5f * sc, r.Width - 1 * sc, r.Height - 5 * sc);
                    using (var path = Theme.Round(rr, 2.5f * sc)) g.DrawPath(p, path);
                    float sx = rr.X + rr.Width * 0.36f;
                    g.DrawLine(p, sx, rr.Top, sx, rr.Bottom);
                    using var thin = new Pen(c, 1.2f * sc) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(thin, rr.X + 2.5f * sc, rr.Y + 3 * sc, sx - 2.5f * sc, rr.Y + 3 * sc);
                    g.DrawLine(thin, rr.X + 2.5f * sc, rr.Y + 5.5f * sc, sx - 2.5f * sc, rr.Y + 5.5f * sc);
                    break;
                }
                case Glyph.ChevronLeft:
                    g.DrawLines(p, new[] { new PointF(cx + h * 0.5f, cy - h), new PointF(cx - h * 0.5f, cy), new PointF(cx + h * 0.5f, cy + h) });
                    break;
                case Glyph.ChevronRight:
                    g.DrawLines(p, new[] { new PointF(cx - h * 0.5f, cy - h), new PointF(cx + h * 0.5f, cy), new PointF(cx - h * 0.5f, cy + h) });
                    break;
                case Glyph.Import:
                    g.DrawLine(p, cx, cy - h, cx, cy + h * 0.4f);
                    g.DrawLines(p, new[] { new PointF(cx - h * 0.55f, cy - h * 0.1f), new PointF(cx, cy + h * 0.45f), new PointF(cx + h * 0.55f, cy - h * 0.1f) });
                    g.DrawLines(p, new[] { new PointF(cx - h, cy + h * 0.5f), new PointF(cx - h, cy + h), new PointF(cx + h, cy + h), new PointF(cx + h, cy + h * 0.5f) });
                    break;
                case Glyph.Export:
                    g.DrawLine(p, cx, cy + h * 0.4f, cx, cy - h);
                    g.DrawLines(p, new[] { new PointF(cx - h * 0.55f, cy - h * 0.45f), new PointF(cx, cy - h), new PointF(cx + h * 0.55f, cy - h * 0.45f) });
                    g.DrawLines(p, new[] { new PointF(cx - h, cy + h * 0.5f), new PointF(cx - h, cy + h), new PointF(cx + h, cy + h), new PointF(cx + h, cy + h * 0.5f) });
                    break;
                case Glyph.Comment:
                {
                    using var b = new SolidBrush(c);
                    g.FillEllipse(b, cx - h, cy - h, 2 * h, 2 * h);
                    break;
                }
                case Glyph.Image:
                {
                    var rr = new RectangleF(cx - h * 1.1f, cy - h * 0.85f, h * 2.2f, h * 1.7f);
                    using (var path = Theme.Round(rr, 2 * sc)) g.DrawPath(p, path);
                    g.DrawLines(p, new[] { new PointF(rr.Left + 2 * sc, rr.Bottom - 2 * sc), new PointF(cx - h * 0.2f, cy), new PointF(cx + h * 0.3f, cy + h * 0.4f), new PointF(rr.Right - 2 * sc, cy - h * 0.2f) });
                    break;
                }
            }
        }
    }

    /// <summary>Fensterknöpfe (Minimieren, Maximieren, Schließen) für die eigene Titelleiste.</summary>
    public sealed class WindowButton : FlatControl
    {
        public enum Kind { Minimize, Maximize, Close }
        public Kind ButtonKind;
        public bool Maximized;

        protected override void WndProc(ref Message m)
        {
            // Oberer Rand bleibt zum Ändern der Fenstergröße frei
            if (m.Msg == 0x84 && !Maximized)
            {
                long lp = m.LParam.ToInt64();
                var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                if (p.Y < S(5)) { m.Result = (IntPtr)(-1); return; }
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color fg = Theme.Text;
            if (ButtonKind == Kind.Close && (hover || pressed))
            {
                g.Clear(pressed ? Color.FromArgb(200, 40, 30) : Color.FromArgb(232, 17, 35));
                fg = Color.White;
            }
            else if (pressed) g.Clear(Theme.Pressed);
            else if (hover) g.Clear(Theme.Hover);
            g.SmoothingMode = ButtonKind == Kind.Close ? SmoothingMode.AntiAlias : SmoothingMode.None;
            using var p = new Pen(fg, Math.Max(1, Sf(1)));
            float cx = Width / 2f, cy = Height / 2f, h = Sf(5);
            switch (ButtonKind)
            {
                case Kind.Minimize: g.DrawLine(p, cx - h, cy, cx + h, cy); break;
                case Kind.Maximize:
                    if (Maximized)
                    {
                        g.DrawRectangle(p, cx - h, cy - h + Sf(2), 2 * h - Sf(2), 2 * h - Sf(2));
                        g.DrawLines(p, new[] { new PointF(cx - h + Sf(2), cy - h), new PointF(cx + h, cy - h), new PointF(cx + h, cy + h - Sf(2)) });
                    }
                    else g.DrawRectangle(p, cx - h, cy - h, 2 * h, 2 * h);
                    break;
                case Kind.Close:
                    g.DrawLine(p, cx - h, cy - h, cx + h, cy + h);
                    g.DrawLine(p, cx - h, cy + h, cx + h, cy - h);
                    break;
            }
        }
    }

    /// <summary>Segmentumschalter.</summary>
    public sealed class SegmentedControl : FlatControl
    {
        private string[] items = Array.Empty<string>();
        private int selected;
        private int hoverIndex = -1;

        public event EventHandler SelectedIndexChanged;

        public SegmentedControl()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        public string[] Items { get => items; set { items = value ?? Array.Empty<string>(); Invalidate(); } }
        public int SelectedIndex
        {
            get => selected;
            set
            {
                if (value == selected || value < 0 || value >= items.Length) return;
                selected = value;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public int PreferredWidth => items.Sum(i => Theme.Measure(i, Theme.UiFont(this, 13, FontStyle.Bold)).Width + S(28)) + S(4);

        private RectangleF Seg(int i)
        {
            float w = (Width - Sf(4)) / Math.Max(1, items.Length);
            return new RectangleF(Sf(2) + i * w, Sf(2), w, Height - Sf(4));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = -1;
            for (int i = 0; i < items.Length; i++) if (Seg(i).Contains(e.Location)) h = i;
            if (h != hoverIndex) { hoverIndex = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            for (int i = 0; i < items.Length; i++) if (Seg(i).Contains(e.Location)) SelectedIndex = i;
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) SelectedIndex = Math.Max(0, selected - 1);
            if (e.KeyCode == Keys.Right) SelectedIndex = Math.Min(items.Length - 1, selected + 1);
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HQ(g);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            float rad = Sf(7);
            Theme.FillRound(g, Color.FromArgb(228, 228, 232), r, rad);
            for (int i = 0; i < items.Length; i++)
            {
                var s = Seg(i);
                if (i == selected)
                {
                    var sr = new RectangleF(s.X + Sf(0.5f), s.Y, s.Width - Sf(1), s.Height);
                    Theme.FillRound(g, Color.FromArgb(24, 0, 0, 0), new RectangleF(sr.X, sr.Y + Sf(0.8f), sr.Width, sr.Height), rad - Sf(1.5f));
                    Theme.FillRound(g, Color.White, sr, rad - Sf(1.5f));
                }
                else if (i == hoverIndex) Theme.FillRound(g, Color.FromArgb(216, 216, 222), s, rad - Sf(1.5f));
                else if (i > 0 && i - 1 != selected)
                {
                    using var p = new Pen(Color.FromArgb(200, 200, 206), Sf(1));
                    g.DrawLine(p, s.X, s.Y + s.Height * 0.25f, s.X, s.Bottom - s.Height * 0.25f);
                }
                var f = Theme.UiFont(this, 13, i == selected ? FontStyle.Bold : FontStyle.Regular);
                Theme.DrawText(g, items[i], f, Theme.Text, Rectangle.Round(s), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            if (Focused && ShowFocusCues) Theme.DrawRound(g, Color.FromArgb(120, Theme.Accent), new RectangleF(1, 1, Width - 3, Height - 3), rad, Sf(2));
        }
    }

    /// <summary>Eintrag eines Popup-Menüs.</summary>
    public sealed class PopupItem
    {
        public string Text;
        public object Value;
        public bool Separator;
        public bool Header;   // nicht wählbare Überschrift
        public int Indent;
        public bool Bold;
        public static PopupItem Sep() => new PopupItem { Separator = true };
        public override string ToString() => Text;
    }

    /// <summary>Popup-Button (Auswahlliste) im macOS-Stil.</summary>
    public sealed class PopupButton : FlatControl
    {
        private List<PopupItem> items = new List<PopupItem>();
        private int selected = -1;
        public event EventHandler SelectedIndexChanged;
        public string Label { get; set; } // z. B. „Jahr“

        public PopupButton()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        public List<PopupItem> Items
        {
            get => items;
            set { items = value ?? new List<PopupItem>(); if (selected >= items.Count) selected = -1; Invalidate(); }
        }

        public int SelectedIndex
        {
            get => selected;
            set
            {
                if (value == selected) return;
                selected = value;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public object SelectedValue => selected >= 0 && selected < items.Count ? items[selected].Value : null;

        /// <summary>Wert setzen, ohne das Ereignis auszulösen.</summary>
        public void SetValueSilently(object v)
        {
            int idx = items.FindIndex(i => !i.Separator && !i.Header && Equals(i.Value, v));
            selected = idx;
            Invalidate();
        }

        public void SelectValue(object v)
        {
            int idx = items.FindIndex(i => !i.Separator && !i.Header && Equals(i.Value, v));
            if (idx >= 0) SelectedIndex = idx;
        }

        public int PreferredWidth
        {
            get
            {
                var f = Theme.UiFont(this, 13);
                int w = items.Where(i => !i.Separator).Select(i => Theme.Measure(i.Text ?? "", f).Width).DefaultIfEmpty(40).Max();
                return Math.Min(S(320), w + S(40));
            }
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || (e.Alt && e.KeyCode == Keys.Down)) { ShowMenu(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int d = e.KeyCode == Keys.Down ? 1 : -1;
                for (int i = selected + d; i >= 0 && i < items.Count; i += d)
                    if (!items[i].Separator && !items[i].Header) { SelectedIndex = i; break; }
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { Focus(); ShowMenu(); }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private void ShowMenu()
        {
            var menu = new MacMenu();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it.Separator) { menu.Items.Add(new ToolStripSeparator()); continue; }
                int idx = i;
                var mi = new ToolStripMenuItem(new string(' ', it.Indent * 3) + it.Text) { Checked = i == selected };
                if (it.Bold) mi.Font = Theme.UiFont(this, 13, FontStyle.Bold);
                if (it.Header) mi.Enabled = false;
                else mi.Click += (s, e) => SelectedIndex = idx;
                menu.Items.Add(mi);
            }
            pressed = false;
            menu.Closed += (s, e) => { Invalidate(); BeginInvoke(new Action(menu.Dispose)); };
            menu.Show(this, new Point(0, Height + S(2)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HQ(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float rad = Sf(6);
            Theme.FillRound(g, Color.FromArgb(16, 0, 0, 0), new RectangleF(r.X, r.Y + Sf(1), r.Width, r.Height), rad);
            Theme.FillRound(g, pressed ? Theme.Pressed : hover ? Color.FromArgb(250, 250, 252) : Color.White, r, rad);
            Theme.DrawRound(g, Theme.ControlBorder, r, rad);
            if (Focused && ShowFocusCues) Theme.DrawRound(g, Color.FromArgb(120, Theme.Accent), new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), rad, Sf(2));
            var text = selected >= 0 && selected < items.Count ? items[selected].Text : "";
            var f = Theme.UiFont(this, 13);
            Theme.DrawText(g, text, f, Enabled ? Theme.Text : Theme.Tertiary, new Rectangle(S(10), 0, Width - S(34), Height),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            // Doppelpfeil
            float cx = Width - Sf(15), cy = Height / 2f;
            var box = new RectangleF(Width - Sf(24), Sf(4), Sf(19), Height - Sf(8));
            Theme.FillRound(g, Enabled ? Theme.Accent : Theme.Tertiary, box, Sf(4.5f));
            using var p = new Pen(Color.White, Sf(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            cx = box.X + box.Width / 2;
            g.DrawLines(p, new[] { new PointF(cx - Sf(3), cy - Sf(2)), new PointF(cx, cy - Sf(5)), new PointF(cx + Sf(3), cy - Sf(2)) });
            g.DrawLines(p, new[] { new PointF(cx - Sf(3), cy + Sf(2)), new PointF(cx, cy + Sf(5)), new PointF(cx + Sf(3), cy + Sf(2)) });
        }
    }

    /// <summary>Checkbox im macOS-Stil.</summary>
    public sealed class MacCheckBox : FlatControl
    {
        private bool isChecked;
        public event EventHandler CheckedChanged;

        public MacCheckBox()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        public bool Checked
        {
            get => isChecked;
            set { if (isChecked == value) return; isChecked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
        }

        public void SetCheckedSilently(bool v) { isChecked = v; Invalidate(); }

        public int PreferredWidth => S(24) + Theme.Measure(Text ?? "", Theme.UiFont(this, 13)).Width + S(4);

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.HQ(g);
            float bs = Sf(16);
            var box = new RectangleF(Sf(1), (Height - bs) / 2f, bs, bs);
            if (isChecked)
            {
                Theme.FillRound(g, Enabled ? (pressed ? Color.FromArgb(0, 96, 214) : Theme.Accent) : Theme.Tertiary, box, Sf(4));
                using var p = new Pen(Color.White, Sf(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(p, new[] { new PointF(box.X + bs * 0.25f, box.Y + bs * 0.52f), new PointF(box.X + bs * 0.43f, box.Y + bs * 0.7f), new PointF(box.X + bs * 0.76f, box.Y + bs * 0.32f) });
            }
            else
            {
                Theme.FillRound(g, pressed ? Theme.Pressed : Color.White, box, Sf(4));
                Theme.DrawRound(g, Color.FromArgb(178, 178, 186), box, Sf(4));
            }
            if (Focused && ShowFocusCues) Theme.DrawRound(g, Color.FromArgb(120, Theme.Accent), RectangleF.Inflate(box, Sf(2), Sf(2)), Sf(5), Sf(2));
            Theme.DrawText(g, Text, Theme.UiFont(this, 13), Enabled ? Theme.Text : Theme.Tertiary, new Rectangle(S(24), 0, Width - S(24), Height),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>Textfeld mit abgerundetem Rahmen und Fokusring.</summary>
    public sealed class MacTextBox : Control
    {
        public readonly TextBox Box;
        private readonly bool multi;

        public MacTextBox(bool multiline = false)
        {
            multi = multiline;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Box = new TextBox { BorderStyle = BorderStyle.None, Multiline = multiline, AcceptsReturn = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, BackColor = Color.White, ForeColor = Theme.Text };
            Box.GotFocus += (s, e) => Invalidate();
            Box.LostFocus += (s, e) => Invalidate();
            Controls.Add(Box);
            BackColor = Color.White;
        }

        public override string Text { get => Box.Text; set => Box.Text = value; }
        public bool RightAlign { set => Box.TextAlign = value ? HorizontalAlignment.Right : HorizontalAlignment.Left; }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Box.Focus(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Box.Font = Theme.UiFont(this, 13);
            int pad = Theme.S(this, 8);
            if (multi) Box.Bounds = new Rectangle(pad, Theme.S(this, 6), Width - 2 * pad + Theme.S(this, 4), Height - Theme.S(this, 12));
            else
            {
                int h = Box.PreferredHeight;
                Box.Bounds = new Rectangle(pad, (Height - h) / 2, Width - 2 * pad, h);
            }
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            Theme.HQ(g);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            float rad = Theme.Sf(this, 6);
            Theme.FillRound(g, Color.White, r, rad);
            if (Box.Focused)
            {
                Theme.DrawRound(g, Color.FromArgb(110, Theme.Accent), new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), rad + 1, Theme.Sf(this, 3));
                Theme.DrawRound(g, Theme.Accent, r, rad);
            }
            else Theme.DrawRound(g, Theme.ControlBorder, r, rad);
        }
    }

    /// <summary>Menüdarstellung im macOS-Stil.</summary>
    public sealed class MacMenuRenderer : ToolStripProfessionalRenderer
    {
        public MacMenuRenderer() : base(new MacColors()) { RoundedEdges = true; }

        private sealed class MacColors : ProfessionalColorTable
        {
            public override Color MenuBorder => Color.FromArgb(200, 200, 206);
            public override Color ToolStripDropDownBackground => Color.FromArgb(250, 250, 251);
            public override Color ImageMarginGradientBegin => Color.FromArgb(250, 250, 251);
            public override Color ImageMarginGradientMiddle => Color.FromArgb(250, 250, 251);
            public override Color ImageMarginGradientEnd => Color.FromArgb(250, 250, 251);
            public override Color SeparatorDark => Color.FromArgb(222, 222, 226);
            public override Color SeparatorLight => Color.FromArgb(250, 250, 251);
            public override Color MenuItemSelected => Theme.Accent;
            public override Color MenuItemBorder => Theme.Accent;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g = e.Graphics;
            Theme.HQ(g);
            float sc = e.ToolStrip.DeviceDpi / 96f;
            var r = new RectangleF(4 * sc, 1, e.Item.Width - 8 * sc, e.Item.Height - 2);
            Theme.FillRound(g, Theme.Accent, r, 5 * sc);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Theme.Tertiary : e.Item.Selected ? Color.White : Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            Theme.HQ(g);
            float sc = e.ToolStrip.DeviceDpi / 96f;
            var r = e.ImageRectangle;
            using var p = new Pen(e.Item.Selected ? Color.White : Theme.Text, 1.8f * sc) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f;
            g.DrawLines(p, new[] { new PointF(x - 5 * sc, y), new PointF(x - 1.5f * sc, y + 3.5f * sc), new PointF(x + 5 * sc, y - 4 * sc) });
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item != null && e.Item.Selected ? Color.White : Theme.SecondaryText;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            float sc = e.ToolStrip.DeviceDpi / 96f;
            int y = e.Item.Height / 2;
            using var p = new Pen(Color.FromArgb(222, 222, 226), Math.Max(1, sc));
            e.Graphics.DrawLine(p, 10 * sc, y, e.Item.Width - 10 * sc, y);
        }
    }

    /// <summary>Kontextmenü im macOS-Stil.</summary>
    public sealed class MacMenu : ContextMenuStrip
    {
        public MacMenu()
        {
            Renderer = new MacMenuRenderer();
            ShowImageMargin = false;
            ShowCheckMargin = true;
            DropShadowEnabled = true;
            Padding = new Padding(0, 4, 0, 4);
            Opening += (s, e) => { Font = Theme.Font(13 * DeviceDpi / 96f); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.RoundCorners(Handle, true);
        }

        public ToolStripMenuItem Add(string text, Action action, string shortcut = null, bool enabled = true)
        {
            var mi = new ToolStripMenuItem(text) { Enabled = enabled, ShortcutKeyDisplayString = shortcut };
            if (action != null) mi.Click += (s, e) => action();
            Items.Add(mi);
            return mi;
        }

        public void Sep()
        {
            if (Items.Count > 0 && !(Items[Items.Count - 1] is ToolStripSeparator)) Items.Add(new ToolStripSeparator());
        }

        public static void Style(ToolStripDropDown dd)
        {
            dd.Renderer = new MacMenuRenderer();
        }
    }

    /// <summary>Einfaches Textlabel ohne Hintergrund.</summary>
    public sealed class MacLabel : Control
    {
        public float SizePx = 13;
        public FontStyle FontStyleValue = FontStyle.Regular;
        public Color Color = Theme.Text;
        public TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

        public MacLabel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        public int PreferredWidth => Theme.Measure(Text ?? "", Theme.UiFont(this, SizePx, FontStyleValue)).Width + Theme.S(this, 4);

        public int PreferredHeightFor(int width)
        {
            var sz = TextRenderer.MeasureText(Text ?? "", Theme.UiFont(this, SizePx, FontStyleValue), new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return sz.Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.DrawText(e.Graphics, Text, Theme.UiFont(this, SizePx, FontStyleValue), Enabled ? Color : Theme.Tertiary, ClientRectangle, Flags);
        }
    }
}
