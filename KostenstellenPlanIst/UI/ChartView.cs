using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using PlanIst.Model;
using PlanIst.Report;

namespace PlanIst.UI
{
    /// <summary>Interaktive IBCS-Grafik: Datenpunkte wählen, kommentieren, Marken verschieben, blättern.</summary>
    public sealed class ChartView : FlatControl
    {
        private readonly DataStore ds;
        public ReportOptions Options = new ReportOptions { Interactive = true };
        private RenderResult last;
        private Comment dragComment;
        private Point dragStart;
        private bool dragMoved;

        /// <summary>Kommentar zum Datenpunkt (Objekt, Monat) bearbeiten.</summary>
        public event Action<string, int> CommentRequested;
        public event EventHandler PageChanged;

        public ChartView(DataStore ds)
        {
            this.ds = ds;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Color.White;
        }

        public RenderResult LastResult => last;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Options.Interactive = true;
            last = ReportRenderer.Render(g, new RectangleF(0, 0, Width, Height), Sc, ds, Options);
            if (Focused && ShowFocusCues)
            {
                using var p = new Pen(Color.FromArgb(60, Theme.Accent), Sf(2));
                g.DrawRectangle(p, 1, 1, Width - 3, Height - 3);
            }
        }

        private MarkerHit MarkerAt(Point p) =>
            last?.Markers.LastOrDefault(m => Math.Pow(p.X - m.Center.X, 2) + Math.Pow(p.Y - m.Center.Y, 2) <= Math.Pow(m.Radius + Sf(3), 2));

        private Comment FooterAt(Point p) => last?.FooterItems.FirstOrDefault(f => f.Rect.Contains(p)).Comment;

        private HitPoint PointAt(Point p) => last?.Points.LastOrDefault(h => h.Rect.Contains(p) && h.Month > 0) ?? last?.Points.FirstOrDefault(h => h.Rect.Contains(p));

        public string SelectionDescription()
        {
            if (Options.SelComment != null) return Describe(Options.SelComment.Object, Options.SelComment.Month);
            if (Options.SelObject != null) return Describe(Options.SelObject, Options.SelMonth);
            return null;
        }

        public string Describe(string obj, int month)
        {
            var sel = Selection.FromObject(obj);
            string when = month > 0 ? Fmt.MonthLong[month] + " " + Options.Year
                : Options.View == Report.ReportView.Monthly && obj == Options.Sel.Object ? "Jahr " + Options.Year
                : "kumuliert " + (Options.UpTo > 0 ? Fmt.Range(1, Options.UpTo) : "") + " " + Options.Year;
            return sel.Title(ds) + ", " + when;
        }

        public void ClearSelection()
        {
            Options.SelObject = null; Options.SelMonth = -1; Options.SelComment = null;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (last == null) return;
            if (last.PageCount > 1 && e.Button == MouseButtons.Left)
            {
                if (last.PrevPage.Contains(e.Location)) { SetPage(Options.Page - 1); return; }
                if (last.NextPage.Contains(e.Location)) { SetPage(Options.Page + 1); return; }
            }
            var m = MarkerAt(e.Location);
            if (m != null)
            {
                Options.SelComment = m.Comment;
                Options.SelObject = m.Comment.Object; Options.SelMonth = m.Comment.Month;
                if (e.Button == MouseButtons.Left && Options.View == PlanIst.Report.ReportView.Monthly)
                {
                    dragComment = m.Comment; dragStart = e.Location; dragMoved = false;
                    Capture = true;
                }
                Invalidate();
                if (e.Button == MouseButtons.Right) ShowMenu(m.Comment.Object, m.Comment.Month, e.Location);
                return;
            }
            var fc = FooterAt(e.Location);
            if (fc != null)
            {
                Options.SelComment = fc; Options.SelObject = fc.Object; Options.SelMonth = fc.Month;
                Invalidate();
                if (e.Button == MouseButtons.Right) ShowMenu(fc.Object, fc.Month, e.Location);
                return;
            }
            var hp = PointAt(e.Location);
            if (hp != null)
            {
                Options.SelObject = hp.Object; Options.SelMonth = hp.Month;
                Options.SelComment = ds.FindComment(hp.Object, Options.Year, hp.Month);
                Invalidate();
                if (e.Button == MouseButtons.Right) ShowMenu(hp.Object, hp.Month, e.Location);
                return;
            }
            ClearSelection();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragComment != null && e.Button == MouseButtons.Left)
            {
                var dx = e.X - dragStart.X; var dy = e.Y - dragStart.Y;
                if (!dragMoved && Math.Abs(dx) + Math.Abs(dy) < S(3)) return;
                dragMoved = true;
                Options.DragComment = dragComment;
                Options.DragDelta = new PointF(dx / Sc, dy / Sc);
                Cursor = Cursors.SizeAll;
                Invalidate();
                return;
            }
            Cursor = MarkerAt(e.Location) != null ? Cursors.SizeAll
                : last != null && last.PageCount > 1 && (last.PrevPage.Contains(e.Location) || last.NextPage.Contains(e.Location)) ? Cursors.Hand
                : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragComment != null)
            {
                var c = dragComment;
                dragComment = null;
                Capture = false;
                Options.DragComment = null;
                if (dragMoved)
                {
                    var d = Options.DragDelta;
                    Options.DragDelta = PointF.Empty;
                    ds.SetCommentOffset(c, (float)Math.Round(c.Dx + d.X, 1), (float)Math.Round(c.Dy + d.Y, 1));
                }
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (Options.SelObject != null) CommentRequested?.Invoke(Options.SelObject, Math.Max(0, Options.SelMonth));
        }

        private void ShowMenu(string obj, int month, Point p)
        {
            var c = ds.FindComment(obj, Options.Year, month);
            var menu = new MacMenu();
            menu.Add(c == null ? "Kommentar hinzufügen…" : "Kommentar bearbeiten…", () => CommentRequested?.Invoke(obj, month), "Enter");
            if (c != null)
            {
                menu.Add("Kommentar löschen", () => { ds.DeleteComment(c); ClearSelection(); }, "Entf");
                menu.Add("Marke an Standardposition", () => ds.SetCommentOffset(c, 0, 0)).Enabled = c.HasOffset;
            }
            menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, p);
        }

        public void SetPage(int page)
        {
            if (last == null) return;
            page = Math.Clamp(page, 0, Math.Max(0, last.PageCount - 1));
            if (page == Options.Page) return;
            Options.Page = page;
            ClearSelection();
            PageChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys k)
        {
            var kc = k & Keys.KeyCode;
            return kc == Keys.Left || kc == Keys.Right || kc == Keys.Up || kc == Keys.Down || kc == Keys.Enter || base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (last == null) return;
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    if (Options.SelComment != null) CommentRequested?.Invoke(Options.SelComment.Object, Options.SelComment.Month);
                    else if (Options.SelObject != null) CommentRequested?.Invoke(Options.SelObject, Math.Max(0, Options.SelMonth));
                    e.Handled = true;
                    break;
                case Keys.Delete:
                    var c = Options.SelComment ?? (Options.SelObject != null ? ds.FindComment(Options.SelObject, Options.Year, Math.Max(0, Options.SelMonth)) : null);
                    if (c != null) { ds.DeleteComment(c); Options.SelComment = null; Invalidate(); }
                    e.Handled = true;
                    break;
                case Keys.PageDown: SetPage(Options.Page + 1); e.Handled = true; break;
                case Keys.PageUp: SetPage(Options.Page - 1); e.Handled = true; break;
                case Keys.Escape: ClearSelection(); e.Handled = true; break;
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                {
                    var pts = last.Points;
                    if (pts.Count == 0) break;
                    int idx = pts.FindIndex(p => p.Object == Options.SelObject && p.Month == Options.SelMonth);
                    bool fwd = e.KeyCode == Keys.Right || e.KeyCode == Keys.Down;
                    // Reihenfolge: Monatsverlauf nach X, Zeilen nach Y
                    var ordered = pts.OrderBy(p => Options.View == Report.ReportView.Monthly ? p.Rect.X : p.Rect.Y).ToList();
                    int oi = idx < 0 ? -1 : ordered.IndexOf(pts[idx]);
                    int ni = oi < 0 ? 0 : Math.Clamp(oi + (fwd ? 1 : -1), 0, ordered.Count - 1);
                    var np = ordered[ni];
                    Options.SelObject = np.Object; Options.SelMonth = np.Month;
                    Options.SelComment = ds.FindComment(np.Object, Options.Year, np.Month);
                    Invalidate();
                    e.Handled = true;
                    break;
                }
            }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }
}
