using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using PlanIst.Model;
using PlanIst.Report;

namespace PlanIst.UI
{
    /// <summary>Auswertung (IBCS) mit Steuerleiste und interaktiver Grafik.</summary>
    public sealed class ReportPanel : Control
    {
        private readonly DataStore ds;
        private readonly Settings settings;
        public readonly ChartView View;
        private readonly PopupButton view = new PopupButton(), sel = new PopupButton(), year = new PopupButton(), upTo = new PopupButton(), unit = new PopupButton();
        private readonly MacLabel lView = Lbl("Ansicht"), lSel = Lbl("Auswahl"), lYear = Lbl("Jahr"), lUpTo = Lbl("bis"), lUnit = Lbl("Einheit");
        private readonly MacCheckBox costs = new MacCheckBox { Text = "Kosten" };
        private readonly MacCheckBox kpis = new MacCheckBox { Text = "Kennzahlen" };
        private readonly MacCheckBox groups = new MacCheckBox { Text = "Gruppen" };
        private readonly MacButton comment = new MacButton { Text = "Kommentar…", Glyph = Glyph.Comment };
        private readonly MacButton png = new MacButton { Text = "Als PNG sichern…", Glyph = Glyph.Image };
        private int? upToOverride;
        private bool showGroups;
        private bool updating;

        public event Action<Selection> SelectionPicked;
        public event Action<int> YearPicked;
        public event EventHandler OptionsChanged;

        private static MacLabel Lbl(string t) => new MacLabel { Text = t, SizePx = 12.5f, Color = Theme.SecondaryText, Flags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine };

        public ReportPanel(DataStore ds, Settings settings)
        {
            this.ds = ds; this.settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            View = new ChartView(ds);
            foreach (var c in new Control[] { lView, view, lSel, sel, lYear, year, lUpTo, upTo, lUnit, unit, costs, kpis, groups, comment, png, View }) Controls.Add(c);

            view.Items = new List<PopupItem>
            {
                new PopupItem { Text = "Monatsverlauf", Value = 0 },
                new PopupItem { Text = "Kostenstellenvergleich", Value = 1 },
                new PopupItem { Text = "Größte Abweichungen", Value = 2 },
            };
            unit.Items = new List<PopupItem>
            {
                new PopupItem { Text = "EUR", Value = 0 },
                new PopupItem { Text = "TEUR", Value = 1 },
                new PopupItem { Text = "Mio. EUR", Value = 2 },
            };
            var upItems = new List<PopupItem> { new PopupItem { Text = "kein Ist", Value = 0 } };
            for (int m = 1; m <= 12; m++) upItems.Add(new PopupItem { Text = Fmt.MonthLong[m], Value = m });
            upTo.Items = upItems;

            var o = View.Options;
            o.View = (ReportView)Math.Clamp(settings.GetInt("auswertung.ansicht", 0), 0, 2);
            o.Unit = (Unit)Math.Clamp(settings.GetInt("auswertung.einheit", 1), 0, 2);
            o.Costs = settings.GetBool("auswertung.kosten", true);
            o.Kpis = settings.GetBool("auswertung.kennzahlen", true);
            o.ByGroups = settings.GetBool("auswertung.gruppen", false);
            view.SetValueSilently((int)o.View);
            unit.SetValueSilently((int)o.Unit);
            costs.SetCheckedSilently(o.Costs);
            kpis.SetCheckedSilently(o.Kpis);
            groups.SetCheckedSilently(o.ByGroups);

            view.SelectedIndexChanged += (s, e) => { if (updating) return; o.View = (ReportView)(int)view.SelectedValue; o.Page = 0; View.ClearSelection(); settings.Set("auswertung.ansicht", (int)o.View); Changed(); };
            unit.SelectedIndexChanged += (s, e) => { if (updating) return; o.Unit = (Unit)(int)unit.SelectedValue; settings.Set("auswertung.einheit", (int)o.Unit); Changed(); };
            upTo.SelectedIndexChanged += (s, e) => { if (updating) return; upToOverride = (int)upTo.SelectedValue; o.UpTo = upToOverride.Value; Changed(); };
            year.SelectedIndexChanged += (s, e) => { if (updating) return; YearPicked?.Invoke((int)year.SelectedValue); };
            sel.SelectedIndexChanged += (s, e) => { if (updating) return; SelectionPicked?.Invoke(Selection.FromObject((string)sel.SelectedValue)); };
            costs.CheckedChanged += (s, e) => { if (updating) return; o.Costs = costs.Checked; settings.Set("auswertung.kosten", o.Costs); Changed(); };
            kpis.CheckedChanged += (s, e) => { if (updating) return; o.Kpis = kpis.Checked; settings.Set("auswertung.kennzahlen", o.Kpis); Changed(); };
            groups.CheckedChanged += (s, e) => { if (updating) return; o.ByGroups = groups.Checked; o.Page = 0; settings.Set("auswertung.gruppen", o.ByGroups); Changed(); };
            comment.Click += (s, e) => CommentForSelection();
            png.Click += (s, e) => SavePng();
            View.CommentRequested += EditComment;
            View.PageChanged += (s, e) => View.Invalidate();
        }

        public ReportOptions Options => View.Options;

        private void Changed()
        {
            UpdateVisibility();
            View.Invalidate();
            OptionsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Auswahl und Jahr übernehmen und Steuerelemente aktualisieren.</summary>
        public void Show(Selection s, int y, bool yearChanged)
        {
            var o = View.Options;
            if (o.Sel != s || o.Year != y) { o.Page = 0; View.ClearSelection(); }
            if (yearChanged) upToOverride = null;
            o.Sel = s; o.Year = y;
            RefreshData();
        }

        public void RefreshData()
        {
            var o = View.Options;
            if (!o.Sel.IsValid(ds)) o.Sel = Selection.All;
            updating = true;
            try
            {
                // Auswahl
                var items = new List<PopupItem> { new PopupItem { Text = "Alle Kostenstellen", Value = "*", Bold = true } };
                if (ds.Groups.Count > 0 || ds.HasUngrouped) items.Add(PopupItem.Sep());
                foreach (var g in ds.Groups) items.Add(new PopupItem { Text = "Gruppe " + g, Value = "G:" + g });
                if (ds.HasUngrouped) items.Add(new PopupItem { Text = "Ohne Gruppe", Value = "U" });
                if (ds.CostCenters.Count > 0) items.Add(PopupItem.Sep());
                foreach (var k in ds.CostCenters) items.Add(new PopupItem { Text = k.Display, Value = "K:" + k.Nr, Indent = 1 });
                sel.Items = items;
                sel.SetValueSilently(o.Sel.Object);

                // Jahre: vorhandene ± 1 und aktuelles
                var ys = new SortedSet<int>(ds.Years()) { DateTime.Today.Year, o.Year };
                var list = ys.ToList();
                year.Items = Enumerable.Range(list.First() - 1, list.Last() - list.First() + 3).Reverse().Select(v => new PopupItem { Text = v.ToString(), Value = v }).ToList();
                year.SetValueSilently(o.Year);

                int def = ReportRenderer.DefaultUpTo(ds, o.Sel, o.Year);
                o.UpTo = upToOverride ?? def;
                upTo.SetValueSilently(o.UpTo);
            }
            finally { updating = false; }
            UpdateVisibility();
            PerformLayout();
            View.Invalidate();
        }

        private void UpdateVisibility()
        {
            var o = View.Options;
            showGroups = o.View == ReportView.Comparison && o.Sel.Kind == SelKind.All;
            groups.Visible = showGroups;
            PerformLayout();
        }

        public void SetCostsFlagChanged(Action<bool> a) => costs.CheckedChanged += (s, e) => a(costs.Checked);

        // ------------------------------------------------------------ Kommentare

        private void CommentForSelection()
        {
            var o = View.Options;
            if (o.SelComment != null) { EditComment(o.SelComment.Object, o.SelComment.Month); return; }
            if (o.SelObject != null) { EditComment(o.SelObject, Math.Max(0, o.SelMonth)); return; }
            // ohne Auswahl: Jahr bzw. Summe der Auswahl
            string obj = o.Sel.Object;
            if (o.View == ReportView.Comparison && o.Sel.Kind == SelKind.Cost)
            {
                var k = ds.FindCostCenter(o.Sel.Key);
                obj = k == null ? obj : "K:" + k.Nr;
            }
            EditComment(obj, 0);
        }

        private void EditComment(string obj, int month)
        {
            var o = View.Options;
            var c = ds.FindComment(obj, o.Year, month);
            using var d = new CommentDialog(View.Describe(obj, month), c);
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            if (d.ResetMarker && c != null) { ds.SetCommentOffset(c, 0, 0); return; }
            ds.SetComment(obj, o.Year, month, d.Value.Replace("\r\n", "\n"));
            o.SelComment = ds.FindComment(obj, o.Year, month);
            o.SelObject = obj; o.SelMonth = month;
            View.Invalidate();
        }

        // ------------------------------------------------------------ PNG

        public void SavePng()
        {
            var o = View.Options;
            using var sfd = new SaveFileDialog
            {
                Title = "Als PNG sichern",
                Filter = "PNG-Bild (*.png)|*.png",
                FileName = SafeName($"{o.Sel.Title(ds)} {ViewName(o.View)} {o.Year}") + ".png",
                OverwritePrompt = true,
            };
            if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;
            try
            {
                var copy = new ReportOptions
                {
                    View = o.View, Sel = o.Sel, Year = o.Year, UpTo = o.UpTo, Unit = o.Unit, Costs = o.Costs, Kpis = o.Kpis, ByGroups = o.ByGroups, Page = o.Page,
                };
                float sc = Theme.Scale(View);
                int w = (int)Math.Round(View.Width / sc), h = (int)Math.Round(View.Height / sc);
                Program.SavePng(ds, copy, sfd.FileName, Math.Max(800, w), Math.Max(500, h), 2f, out _);
            }
            catch (Exception ex)
            {
                Dialogs.Message(FindForm(), "PNG konnte nicht gesichert werden", ex.Message, DialogIcon.Error);
            }
        }

        public static string ViewName(ReportView v) => v == ReportView.Monthly ? "Monatsverlauf" : v == ReportView.Comparison ? "Kostenstellenvergleich" : "Größte Abweichungen";

        private static string SafeName(string s)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        // ------------------------------------------------------------ Layout

        private int S(float v) => Theme.S(this, v);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (View == null) return;
            int pad = S(22), h = S(28), gap = S(8);
            int x = pad, y = S(14);
            int maxX = Width - pad;
            void Place(Control c, int w)
            {
                if (c == groups && !showGroups) return;
                if (x + w > maxX && x > pad) { x = pad; y += h + S(8); }
                c.Bounds = new Rectangle(x, y, w, h);
                x += w + gap;
            }
            void Pair(MacLabel l, PopupButton p, int pw)
            {
                int lw = l.PreferredWidth;
                if (x + lw + S(4) + pw > maxX && x > pad) { x = pad; y += h + S(8); }
                l.Bounds = new Rectangle(x, y, lw, h);
                x += lw + S(4);
                p.Bounds = new Rectangle(x, y, pw, h);
                x += pw + S(14);
            }
            Pair(lView, view, Math.Max(S(190), view.PreferredWidth));
            Pair(lSel, sel, Math.Clamp(sel.PreferredWidth, S(170), S(240)));
            Pair(lYear, year, S(80));
            Pair(lUpTo, upTo, S(112));
            Pair(lUnit, unit, S(100));
            Place(costs, costs.PreferredWidth);
            Place(kpis, kpis.PreferredWidth);
            Place(groups, groups.PreferredWidth);
            int bw1 = comment.PreferredWidth, bw2 = png.PreferredWidth;
            if (x + bw1 + bw2 + gap > maxX) { x = pad; y += h + S(8); }
            // Buttons rechtsbündig in der letzten Zeile
            png.Bounds = new Rectangle(maxX - bw2, y, bw2, h);
            comment.Bounds = new Rectangle(png.Left - gap - bw1, y, bw1, h);
            y += h + S(10);
            View.Bounds = new Rectangle(0, y, Width, Height - y);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) PerformLayout(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.White);
            using var p = new Pen(Theme.Separator);
            e.Graphics.DrawLine(p, 0, View.Top - 1, Width, View.Top - 1);
        }
    }
}
