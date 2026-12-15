using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PlanIst.UI
{
    public enum DialogIcon { None, App, Info, Warning, Error }

    /// <summary>
    /// Eigener Dialog im macOS-Stil (keine MessageBox): rahmenlos, abgerundet, mit Schatten,
    /// Titel, Text, Zeilen mit Beschriftung und Buttons rechts unten.
    /// </summary>
    public class DialogBase : Form
    {
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        protected sealed class Item
        {
            public Control C;
            public string Label;
            public float H;
            public float Gap = 10;
            public bool Full;
            public float Width; // 0 = volle Breite
            public MacLabel LabelControl;
        }

        protected string TitleText = "";
        protected string MessageText;
        protected DialogIcon Icon2 = DialogIcon.None;
        protected float DialogWidth = 440;
        protected float LabelWidth = 120;
        protected readonly List<Item> Items = new List<Item>();
        protected readonly List<MacButton> RightButtons = new List<MacButton>();
        protected readonly List<MacButton> LeftButtons = new List<MacButton>();
        private MacLabel titleLabel, messageLabel;

        public DialogBase()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(250, 250, 251);
            DoubleBuffered = true;
            MinimizeBox = MaximizeBox = false;
            Icon = Theme.AppIcon;
            Text = "Kostenstellen Plan-Ist";
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected int S(float v) => Theme.S(this, v);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.RoundCorners(Handle);
        }

        protected Item AddRow(string label, Control c, float h = 30, float width = 0)
        {
            var it = new Item { C = c, Label = label, H = h, Width = width };
            if (label != null)
            {
                it.LabelControl = new MacLabel { Text = label, Flags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine };
                Controls.Add(it.LabelControl);
            }
            Controls.Add(c);
            Items.Add(it);
            return it;
        }

        protected Item AddFull(Control c, float h, float gap = 10)
        {
            var it = new Item { C = c, H = h, Full = true, Gap = gap };
            Controls.Add(c);
            Items.Add(it);
            return it;
        }

        protected MacLabel AddNote(string text, float gap = 6, Color? color = null)
        {
            var l = new MacLabel { Text = text, SizePx = 12, Color = color ?? Theme.SecondaryText, Flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak };
            AddFull(l, -1, gap);
            return l;
        }

        protected MacButton AddButton(string text, DialogResult dr, ButtonStyle style = ButtonStyle.Normal, bool left = false)
        {
            var b = new MacButton { Text = text, DialogResult = dr, Style = style };
            Controls.Add(b);
            (left ? LeftButtons : RightButtons).Add(b);
            if (style == ButtonStyle.Primary || style == ButtonStyle.Danger) AcceptButton = b;
            if (dr == DialogResult.Cancel) CancelButton = b;
            return b;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            DoLayoutDialog();
            if (Owner != null)
            {
                var ob = Owner.Bounds;
                Location = new Point(ob.Left + (ob.Width - Width) / 2, ob.Top + Math.Max(S(60), (ob.Height - Height) / 3));
            }
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            DoLayoutDialog();
        }

        protected virtual void DoLayoutDialog()
        {
            int pad = S(22);
            int width = S(DialogWidth);
            int x = pad, y = S(20);
            int iconSize = 0;
            if (Icon2 != DialogIcon.None)
            {
                iconSize = S(52);
                x = pad + iconSize + S(16);
            }
            int inner = width - x - pad;
            if (titleLabel == null)
            {
                titleLabel = new MacLabel { SizePx = 14.5f, FontStyleValue = FontStyle.Bold, Flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak };
                Controls.Add(titleLabel);
                titleLabel.MouseDown += DragMouseDown;
            }
            titleLabel.Text = TitleText;
            int th = titleLabel.PreferredHeightFor(inner);
            titleLabel.Bounds = new Rectangle(x, y, inner, th);
            y += th + S(6);
            if (!string.IsNullOrEmpty(MessageText))
            {
                if (messageLabel == null)
                {
                    messageLabel = new MacLabel { SizePx = 13, Color = Theme.Text, Flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak };
                    Controls.Add(messageLabel);
                    messageLabel.MouseDown += DragMouseDown;
                }
                messageLabel.Text = MessageText;
                int mh = messageLabel.PreferredHeightFor(inner);
                messageLabel.Bounds = new Rectangle(x, y, inner, mh);
                y += mh + S(4);
            }
            y = Math.Max(y, Icon2 != DialogIcon.None ? S(20) + iconSize : y);
            int lw = S(LabelWidth);
            foreach (var it in Items)
            {
                if (!it.C.Visible) continue;
                y += S(it.Gap);
                int h;
                if (it.H < 0 && it.C is MacLabel ml) h = ml.PreferredHeightFor(inner);
                else h = S(it.H);
                if (it.Full)
                {
                    it.C.Bounds = new Rectangle(x, y, inner, h);
                }
                else
                {
                    int cx = x + lw + S(10);
                    int cw = it.Width > 0 ? Math.Min(S(it.Width), x + inner - cx) : x + inner - cx;
                    if (it.LabelControl != null) it.LabelControl.Bounds = new Rectangle(x, y, lw, h);
                    it.C.Bounds = new Rectangle(cx, y, cw, h);
                }
                y += h;
            }
            y += S(22);
            int bh = S(30);
            int bx = width - pad;
            for (int i = RightButtons.Count - 1; i >= 0; i--)
            {
                var b = RightButtons[i];
                if (!b.Visible) continue;
                int bw = Math.Max(S(86), b.PreferredWidth);
                bx -= bw;
                b.Bounds = new Rectangle(bx, y, bw, bh);
                bx -= S(10);
            }
            int lx = pad;
            foreach (var b in LeftButtons)
            {
                if (!b.Visible) continue;
                int bw = Math.Max(S(86), b.PreferredWidth);
                b.Bounds = new Rectangle(lx, y, bw, bh);
                lx += bw + S(10);
            }
            y += bh + S(18);
            ClientSize = new Size(width, y);
            Invalidate();
        }

        protected void Relayout()
        {
            if (IsHandleCreated) DoLayoutDialog();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            using (var p = new Pen(Color.FromArgb(190, 190, 196))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            if (Icon2 != DialogIcon.None)
            {
                Theme.HQ(g);
                int sz = S(52);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                using (var ic = new Icon(Theme.AppIcon, 256, 256))
                using (var bmp = ic.ToBitmap())
                    g.DrawImage(bmp, new Rectangle(S(22), S(20), sz, sz));
                if (Icon2 == DialogIcon.Warning || Icon2 == DialogIcon.Error)
                {
                    int bs = S(22);
                    var br = new RectangleF(S(22) + sz - bs + S(4), S(20) + sz - bs + S(4), bs, bs);
                    using (var b = new SolidBrush(Icon2 == DialogIcon.Error ? Theme.Danger : Color.FromArgb(245, 166, 35))) g.FillEllipse(b, br);
                    Theme.DrawText(g, "!", Theme.Font(S(15), FontStyle.Bold), Color.White, Rectangle.Round(br), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            DragMouseDown(this, e);
        }

        private void DragMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            return base.ProcessDialogKey(keyData);
        }
    }
}
