using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PlanIst.UI
{
    /// <summary>Farben, Schriften und Hilfen im schlichten macOS-Stil.</summary>
    public static class Theme
    {
        public static readonly Color Window = Color.FromArgb(255, 255, 255);
        public static readonly Color TitleBar = Color.FromArgb(246, 246, 247);
        public static readonly Color Sidebar = Color.FromArgb(242, 242, 245);
        public static readonly Color Separator = Color.FromArgb(222, 222, 226);
        public static readonly Color Text = Color.FromArgb(29, 29, 31);
        public static readonly Color SecondaryText = Color.FromArgb(110, 110, 115);
        public static readonly Color Tertiary = Color.FromArgb(160, 160, 166);
        public static readonly Color Accent = Color.FromArgb(10, 122, 255);
        public static readonly Color AccentSoft = Color.FromArgb(222, 235, 255);
        public static readonly Color SelectionInactive = Color.FromArgb(220, 220, 226);
        public static readonly Color ControlBg = Color.White;
        public static readonly Color ControlBorder = Color.FromArgb(206, 206, 212);
        public static readonly Color Hover = Color.FromArgb(232, 232, 236);
        public static readonly Color Pressed = Color.FromArgb(218, 218, 224);
        public static readonly Color Danger = Color.FromArgb(214, 48, 39);
        public static readonly Color GridLine = Color.FromArgb(232, 232, 236);
        public static readonly Color ReadOnlyCell = Color.FromArgb(248, 248, 250);

        public static string FontName = "Segoe UI";

        private static readonly Dictionary<(float, FontStyle), Font> fonts = new Dictionary<(float, FontStyle), Font>();

        /// <summary>Schrift in Pixeln (bereits skaliert übergeben).</summary>
        public static Font Font(float px, FontStyle style = FontStyle.Regular)
        {
            px = (float)Math.Round(px * 2) / 2f;
            var key = (px, style);
            if (!fonts.TryGetValue(key, out var f))
            {
                f = new Font(FontName, px, style, GraphicsUnit.Pixel);
                fonts[key] = f;
            }
            return f;
        }

        public static float Scale(Control c) => (c?.DeviceDpi ?? 96) / 96f;
        public static int S(Control c, float v) => (int)Math.Round(v * Scale(c));
        public static float Sf(Control c, float v) => v * Scale(c);

        public static Font UiFont(Control c, float px = 13, FontStyle st = FontStyle.Regular) => Font(Sf(c, px), st);

        public static GraphicsPath Round(RectangleF r, float rad) => Report.ReportRenderer.RoundRect(r, rad);

        public static void FillRound(Graphics g, Color c, RectangleF r, float rad)
        {
            using var p = Round(r, rad);
            using var b = new SolidBrush(c);
            g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, Color c, RectangleF r, float rad, float width = 1)
        {
            using var p = Round(r, rad);
            using var pen = new Pen(c, width);
            g.DrawPath(pen, p);
        }

        public static void HQ(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }

        public static void DrawText(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, s, f, r, c, flags | TextFormatFlags.NoPrefix);
        }

        public static Size Measure(string s, Font f) =>
            TextRenderer.MeasureText(s, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        private static Icon appIcon;
        public static Icon AppIcon
        {
            get
            {
                if (appIcon != null) return appIcon;
                try
                {
                    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("PlanIst.app.ico");
                    if (s != null) appIcon = new Icon(s);
                }
                catch { }
                return appIcon ?? SystemIcons.Application;
            }
        }

        // -------------------------------------------------- Fenster-Ecken (Windows 11)

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void RoundCorners(IntPtr hwnd, bool small = false)
        {
            try
            {
                int pref = small ? 3 : 2; // DWMWCP_ROUNDSMALL / DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
            }
            catch { }
        }
    }

    /// <summary>Basisklasse für selbst gezeichnete Steuerelemente.</summary>
    public class FlatControl : Control
    {
        protected bool hover, pressed;

        public FlatControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Default;
        }

        protected float Sc => Theme.Scale(this);
        protected int S(float v) => Theme.S(this, v);
        protected float Sf(float v) => Theme.Sf(this, v);

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Invalidate(); }
    }
}
