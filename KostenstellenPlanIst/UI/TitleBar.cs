using System;
using System.Drawing;
using System.Windows.Forms;

namespace PlanIst.UI
{
    /// <summary>
    /// Eigene Titelleiste: Seitenleisten-Knopf „Kostenstellen“, Segmentumschalter Erfassung | Auswertung,
    /// Importieren… / Exportieren… und Fensterknöpfe. Freie Flächen ziehen das Fenster.
    /// </summary>
    public sealed class TitleBar : Control
    {
        public readonly MacButton SidebarToggle = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.Sidebar, Text = "Kostenstellen", TabStop = false };
        public readonly SegmentedControl Mode = new SegmentedControl { Items = new[] { "Erfassung", "Auswertung" }, TabStop = false };
        public readonly MacButton Import = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.Import, Text = "Importieren…", TabStop = false };
        public readonly MacButton Export = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.Export, Text = "Exportieren…", TabStop = false };
        public readonly WindowButton Min = new WindowButton { ButtonKind = WindowButton.Kind.Minimize };
        public readonly WindowButton Max = new WindowButton { ButtonKind = WindowButton.Kind.Maximize };
        public readonly WindowButton Close = new WindowButton { ButtonKind = WindowButton.Kind.Close };
        private string context = "";
        private bool active = true;
        private readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 60000 };
        private string today = TodayText();
        private Rectangle dateRect;

        public TitleBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.TitleBar;
            foreach (var c in new Control[] { SidebarToggle, Mode, Import, Export, Min, Max, Close }) Controls.Add(c);
            // Datum aktualisiert sich nach Mitternacht von selbst
            clock.Tick += (s, e) => { var t = TodayText(); if (t != today) { today = t; PerformLayout(); Invalidate(); } };
            clock.Start();
        }

        /// <summary>Aktuelles Datum für die Kopfzeile, z. B. „Dienstag, 15.12.2026“.</summary>
        private static string TodayText() => DateTime.Today.ToString("dddd, dd.MM.yyyy", Model.Fmt.De);

        protected override void Dispose(bool disposing)
        {
            if (disposing) clock.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>Gewählte Kostenstelle, wenn die Seitenleiste ausgeblendet ist.</summary>
        public string ContextText { get => context; set { context = value ?? ""; Invalidate(); } }
        public bool WindowActive { get => active; set { active = value; Invalidate(); } }

        private int S(float v) => Theme.S(this, v);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Height;
            int bh = S(30), by = (h - bh) / 2;
            int wb = S(46);
            Close.Bounds = new Rectangle(Width - wb, 0, wb, S(34));
            Max.Bounds = new Rectangle(Close.Left - wb, 0, wb, S(34));
            Min.Bounds = new Rectangle(Max.Left - wb, 0, wb, S(34));
            SidebarToggle.Bounds = new Rectangle(S(10), by, SidebarToggle.PreferredWidth, bh);
            int sw = Math.Max(S(230), Mode.PreferredWidth);
            Mode.Bounds = new Rectangle((Width - sw) / 2, (h - S(28)) / 2, sw, S(28));
            int ew = Export.PreferredWidth, iw = Import.PreferredWidth;
            Export.Bounds = new Rectangle(Min.Left - S(12) - ew, by, ew, bh);
            Import.Bounds = new Rectangle(Export.Left - S(4) - iw, by, iw, bh);
            // Bei wenig Platz Segmentumschalter nach links neben den Knopf schieben
            if (Mode.Left < SidebarToggle.Right + S(12) || Mode.Right > Import.Left - S(12))
                Mode.Left = Math.Max(SidebarToggle.Right + S(12), Import.Left - S(12) - sw);
            // Datum links neben „Importieren…“, entfällt bei wenig Platz
            int dw = Theme.Measure(today, Theme.UiFont(this, 13)).Width + S(4);
            int dx = Import.Left - S(12) - dw;
            dateRect = dx >= Mode.Right + S(12) ? new Rectangle(dx, 0, dw, h) : Rectangle.Empty;
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); Invalidate(true); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.TitleBar);
            using (var p = new Pen(Theme.Separator)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
            if (!dateRect.IsEmpty)
                Theme.DrawText(g, today, Theme.UiFont(this, 13), Theme.SecondaryText, dateRect,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            if (!string.IsNullOrEmpty(context))
            {
                int x = SidebarToggle.Right + S(8);
                int w = Mode.Left - S(16) - x;
                if (w > S(40))
                    Theme.DrawText(g, context, Theme.UiFont(this, 13, FontStyle.Bold), active ? Theme.Text : Theme.SecondaryText, new Rectangle(x, 0, w, Height),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1;
            if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }
    }
}
