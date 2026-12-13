using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using PlanIst.Model;

namespace PlanIst.UI
{
    /// <summary>Erfassung: Tabelle Plan/Ist für Kostenstelle und Jahr, Jahresplan verteilen, Plan aus Vorjahres-Ist.</summary>
    public sealed class EntryPanel : Control
    {
        private readonly DataStore ds;
        private readonly MacLabel title = new MacLabel { SizePx = 20, FontStyleValue = FontStyle.Bold };
        private readonly MacLabel subtitle = new MacLabel { SizePx = 13, Color = Theme.SecondaryText };
        private readonly MacButton prevYear = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.ChevronLeft, TabStop = false };
        private readonly MacButton nextYear = new MacButton { Style = ButtonStyle.Toolbar, Glyph = Glyph.ChevronRight, TabStop = false };
        private readonly MacLabel yearLabel = new MacLabel { SizePx = 15, FontStyleValue = FontStyle.Bold, Flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter };
        private readonly MacButton distribute = new MacButton { Text = "Jahresplan verteilen…" };
        private readonly MacButton fromPy = new MacButton { Text = "Plan aus Vorjahres-Ist…" };
        public readonly EntryGrid Grid = new EntryGrid();
        private readonly MacLabel summary = new MacLabel { SizePx = 13, Color = Theme.SecondaryText, Flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak };

        public Selection Sel { get; private set; } = Selection.All;
        public int Year { get; private set; } = DateTime.Today.Year;
        public event Action<int> YearChanged;
        public bool Costs = true;

        public EntryPanel(DataStore ds)
        {
            this.ds = ds;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            foreach (var c in new Control[] { title, subtitle, prevYear, yearLabel, nextYear, distribute, fromPy, Grid, summary }) Controls.Add(c);
            prevYear.Click += (s, e) => YearChanged?.Invoke(Year - 1);
            nextYear.Click += (s, e) => YearChanged?.Invoke(Year + 1);
            distribute.Click += (s, e) => Distribute();
            fromPy.Click += (s, e) => PlanFromPy();
            Grid.ValuesEdited += OnValuesEdited;
        }

        public void Show(Selection sel, int year)
        {
            Sel = sel; Year = year;
            RefreshData();
        }

        public void RefreshData()
        {
            if (!Sel.IsValid(ds)) Sel = Selection.All;
            title.Text = Sel.Title(ds);
            var members = Sel.Members(ds).ToList();
            if (Sel.Kind == SelKind.Cost)
            {
                var k = members.FirstOrDefault();
                subtitle.Text = k == null ? "" : string.IsNullOrEmpty(k.Group) ? "Ohne Gruppe" : "Gruppe " + k.Group;
            }
            else subtitle.Text = $"{members.Count} Kostenstelle{(members.Count == 1 ? "" : "n")} · Summe";
            yearLabel.Text = Year.ToString();
            var cur = Series.Of(ds, members, Year);
            var py = Series.Of(ds, members, Year - 1);
            Grid.Costs = Costs;
            Grid.SetData((double?[])cur.Plan.Clone(), (double?[])cur.Ist.Clone(), (double?[])py.Ist.Clone(), Sel.Kind == SelKind.Cost, Year);
            distribute.Enabled = Sel.Kind == SelKind.Cost;
            fromPy.Enabled = members.Count > 0;
            var an = Analysis.Of(cur, py, Year, cur.LastIstMonth);
            if (cur.AnyIst(1, 12) || cur.AnyPlan(1, 12))
            {
                var parts = new List<string> { $"Plan {Year}: {Fmt.Euro(an.PlYear)} EUR" };
                if (an.HasAc)
                {
                    parts.Add($"Ist {Fmt.Range(1, an.UpTo)}: {Fmt.Euro(an.AcCum)} EUR");
                    parts.Add($"Plan {Fmt.Range(1, an.UpTo)}: {Fmt.Euro(an.PlCum)} EUR");
                    if (an.UpTo < 12) parts.Add($"Erwartung Jahresende (FC): {Fmt.Euro(an.Fc)} EUR");
                }
                summary.Text = string.Join("   ·   ", parts);
            }
            else summary.Text = $"Für {Year} sind noch keine Werte erfasst.";
            PerformLayout();
            Invalidate(true);
        }

        public void FocusGrid() => Grid.Focus();

        private void OnValuesEdited(List<(int row, int month, double? value)> changes)
        {
            if (Sel.Kind != SelKind.Cost) return;
            ds.BeginBatch();
            try
            {
                foreach (var (r, m, v) in changes)
                {
                    if (r == 0) ds.SetPlan(Sel.Key, Year, m, v, false);
                    else ds.SetIst(Sel.Key, Year, m, v, false);
                }
                ds.Commit();
            }
            finally { ds.EndBatch(); }
        }

        private void Distribute()
        {
            if (Sel.Kind != SelKind.Cost) return;
            var cur = Series.Of(ds, Sel, Year);
            var py = Series.Of(ds, Sel, Year - 1);
            var pyArr = Enumerable.Range(0, 13).Select(m => m == 0 ? 0 : py.Ist[m] ?? 0).ToArray();
            using var d = new DistributeDialog(Sel.Title(ds), Year, cur.PlanSum(1, 12), pyArr);
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            ds.BeginBatch();
            try
            {
                for (int m = 1; m <= 12; m++) ds.SetPlan(Sel.Key, Year, m, d.Result[m], false);
                ds.Commit();
            }
            finally { ds.EndBatch(); }
        }

        private void PlanFromPy()
        {
            var members = Sel.Members(ds).ToList();
            if (members.Count == 0) return;
            double sum = 0; int months = 0;
            for (int m = 1; m <= 12; m++)
            {
                bool any = false;
                foreach (var k in members) { var v = ds.Get(k.Nr, Year - 1, m).Ist; if (v.HasValue) { sum += v.Value; any = true; } }
                if (any) months++;
            }
            using var d = new PlanFromPyDialog(Sel.Title(ds), Year, sum, months, members.Count);
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            double f = 1 + d.Percent / 100.0;
            ds.BeginBatch();
            try
            {
                foreach (var k in members)
                    for (int m = 1; m <= 12; m++)
                    {
                        var v = ds.Get(k.Nr, Year - 1, m).Ist;
                        if (v.HasValue) ds.SetPlan(k.Nr, Year, m, Math.Round(v.Value * f, 2), false);
                    }
                ds.Commit();
            }
            finally { ds.EndBatch(); }
        }

        private int S(float v) => Theme.S(this, v);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = S(20);
            int y = S(22);
            int w = Width - 2 * pad;
            // Jahr rechts oben
            int yb = S(30);
            nextYear.Bounds = new Rectangle(Width - pad - yb, y + S(4), yb, yb);
            yearLabel.Bounds = new Rectangle(nextYear.Left - S(64), y + S(4), S(64), yb);
            prevYear.Bounds = new Rectangle(yearLabel.Left - yb, y + S(4), yb, yb);
            title.Bounds = new Rectangle(pad, y, prevYear.Left - pad - S(10), S(30));
            y += S(32);
            subtitle.Bounds = new Rectangle(pad, y, w, S(20));
            y += S(34);
            int bh = S(30);
            distribute.Bounds = new Rectangle(pad, y, Math.Max(S(170), distribute.PreferredWidth), bh);
            fromPy.Bounds = new Rectangle(distribute.Right + S(10), y, Math.Max(S(180), fromPy.PreferredWidth), bh);
            y += bh + S(18);
            Grid.Bounds = new Rectangle(pad, y, w, Grid.PreferredHeight);
            y += Grid.Height + S(10);
            summary.Bounds = new Rectangle(pad, y, w, S(44));
        }

        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); PerformLayout(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) PerformLayout(); }

        protected override void OnPaint(PaintEventArgs e) => e.Graphics.Clear(Color.White);
    }
}
