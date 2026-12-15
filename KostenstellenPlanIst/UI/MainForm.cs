using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PlanIst.IO;
using PlanIst.Model;

namespace PlanIst.UI
{
    /// <summary>Hauptfenster mit eigener Titelleiste, Seitenleiste und den Bereichen Erfassung / Auswertung.</summary>
    public sealed class MainForm : Form
    {
        private readonly DataStore ds;
        private readonly Settings settings;
        private readonly TitleBar titleBar = new TitleBar();
        private readonly Sidebar sidebar;
        private readonly SplitterBar splitter = new SplitterBar();
        private readonly EntryPanel entry;
        private readonly ReportPanel report;
        private readonly ToolTip tips = new ToolTip();
        private bool sidebarHidden;
        private int sidebarWidth;
        private int mode;
        private Selection selection = Selection.All;
        private int year;
        private string lastSaveError;

        public MainForm(DataStore ds, Settings settings)
        {
            this.ds = ds; this.settings = settings;
            Text = "Kostenstellen Plan-Ist";
            Icon = Theme.AppIcon;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            KeyPreview = true;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.Sizable;

            sidebar = new Sidebar(ds);
            entry = new EntryPanel(ds);
            report = new ReportPanel(ds, settings);
            Controls.Add(entry);
            Controls.Add(report);
            Controls.Add(splitter);
            Controls.Add(sidebar);
            Controls.Add(titleBar);

            // Einstellungen
            sidebarHidden = settings.GetBool("seitenleiste.ausgeblendet", false);
            sidebarWidth = settings.GetInt("seitenleiste.breite", 270);
            foreach (var c in settings.GetSet("seitenleiste.eingeklappt")) sidebar.Collapsed.Add(c);
            mode = Math.Clamp(settings.GetInt("modus", 0), 0, 1);
            selection = Selection.FromObject(settings.Get("auswahl", "*"));
            if (!selection.IsValid(ds)) selection = Selection.All;
            year = settings.GetInt("jahr", DateTime.Today.Year);
            entry.Costs = report.Options.Costs;
            RestoreWindow();

            // Titelleiste
            titleBar.Mode.SelectedIndex = mode;
            titleBar.Mode.SelectedIndexChanged += (s, e) => SetMode(titleBar.Mode.SelectedIndex);
            titleBar.SidebarToggle.Click += (s, e) => ToggleSidebar();
            titleBar.Import.Click += (s, e) => ImportIst();
            titleBar.Export.Click += (s, e) => ExportXlsx();
            titleBar.Min.Click += (s, e) => WindowState = FormWindowState.Minimized;
            titleBar.Max.Click += (s, e) => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            titleBar.Close.Click += (s, e) => Close();
            tips.SetToolTip(titleBar.SidebarToggle, "Seitenleiste ein-/ausblenden (Strg+B)");
            tips.SetToolTip(titleBar.Mode, "Erfassung (Strg+1) | Auswertung (Strg+2)");
            tips.SetToolTip(titleBar.Import, "Ist-Werte aus .xlsx, .xlsm oder .csv importieren (Strg+I)");
            tips.SetToolTip(titleBar.Export, "Alle Plan- und Ist-Werte nach .xlsx exportieren (Strg+E)");
            tips.SetToolTip(titleBar.Min, "Minimieren");
            tips.SetToolTip(titleBar.Max, "Maximieren");
            tips.SetToolTip(titleBar.Close, "Schließen");
            tips.SetToolTip(sidebar.AddButton, "Neue Kostenstelle (Strg+N) oder neue Gruppe");
            tips.SetToolTip(sidebar.RemoveButton, "Löschen");

            // Seitenleiste
            sidebar.SetSelectionSilently(selection);
            sidebar.SelectionChanged += (s, e) => SetSelection(sidebar.Selected, fromSidebar: true);
            sidebar.CollapsedChanged += (s, e) => settings.SetSet("seitenleiste.eingeklappt", sidebar.Collapsed);
            sidebar.ContextRequested += ShowSidebarMenu;
            sidebar.EntryActivated += en => { if (en.Sel.Kind == SelKind.Cost) EditCostCenter(ds.FindCostCenter(en.Sel.Key)); else if (en.Sel.Kind == SelKind.Group) RenameGroup(en.Sel.Key); };
            sidebar.DeleteRequested += (s, e) => DeleteSelected();
            sidebar.AddButton.Click += (s, e) => ShowAddMenu();
            sidebar.RemoveButton.Click += (s, e) => DeleteSelected();
            splitter.Dragged += dx =>
            {
                float sc = Theme.Scale(this);
                sidebarWidth = Math.Clamp(sidebarWidth + (int)Math.Round(dx / sc), 200, 520);
                PerformLayout();
            };
            splitter.DragEnded += () => settings.Set("seitenleiste.breite", sidebarWidth);

            // Bereiche
            entry.YearChanged += y => SetYear(y);
            report.YearPicked += y => SetYear(y);
            report.SelectionPicked += s => SetSelection(s, fromSidebar: false);
            report.OptionsChanged += (s, e) => { if (entry.Costs != report.Options.Costs) { entry.Costs = report.Options.Costs; entry.RefreshData(); } };

            ds.Changed += OnDataChanged;
            entry.Show(selection, year);
            report.Show(selection, year, true);
            ApplyMode();
            UpdateContext();
        }

        // ------------------------------------------------------------ Fenster ohne Systemtitel (eigene Titelleiste)

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NCCALCSIZE_PARAMS { public RECT rgrc0, rgrc1, rgrc2; public IntPtr lppos; }
        [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Rahmen neu berechnen lassen (Titel entfernen)
            SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0020 | 0x0002 | 0x0001 | 0x0004 | 0x0010); // FRAMECHANGED|NOMOVE|NOSIZE|NOZORDER|NOACTIVATE
        }

        private int FrameY()
        {
            try
            {
                uint dpi = (uint)DeviceDpi;
                return GetSystemMetricsForDpi(33, dpi) + GetSystemMetricsForDpi(92, dpi); // SM_CYFRAME + SM_CXPADDEDBORDER
            }
            catch { return 8; }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_NCACTIVATE = 0x86;
            const int HTCLIENT = 1, HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                var nc = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(m.LParam);
                int top = nc.rgrc0.top;
                base.WndProc(ref m);
                nc = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(m.LParam);
                nc.rgrc0.top = top + (WindowState == FormWindowState.Maximized ? FrameY() : 0);
                Marshal.StructureToPtr(nc, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT)
                {
                    long lp = m.LParam.ToInt64();
                    var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                    int edge = Theme.S(this, 5);
                    if (WindowState != FormWindowState.Maximized && p.Y < edge)
                        m.Result = (IntPtr)(p.X < Theme.S(this, 14) ? HTTOPLEFT : p.X > ClientSize.Width - Theme.S(this, 14) ? HTTOPRIGHT : HTTOP);
                    else if (p.Y < titleBar.Height) m.Result = (IntPtr)HTCAPTION;
                }
                return;
            }
            if (m.Msg == WM_NCACTIVATE)
            {
                titleBar.WindowActive = m.WParam != IntPtr.Zero;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (titleBar != null)
            {
                titleBar.Max.Maximized = WindowState == FormWindowState.Maximized;
                titleBar.Max.Invalidate();
            }
        }

        private void RestoreWindow()
        {
            var parts = settings.Get("fenster").Split(';');
            var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1400, 900);
            Rectangle b = new Rectangle(wa.Left + wa.Width / 10, wa.Top + wa.Height / 12, Math.Min(1440, wa.Width * 8 / 10), Math.Min(920, wa.Height * 10 / 12));
            bool max = false;
            if (parts.Length >= 4 && parts.Take(4).All(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
            {
                var v = parts.Take(4).Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                var r = new Rectangle(v[0], v[1], v[2], v[3]);
                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)) && r.Width > 400 && r.Height > 300) b = r;
                max = parts.Length >= 5 && parts[4] == "1";
            }
            Bounds = b;
            MinimumSize = new Size(960, 620);
            if (max) WindowState = FormWindowState.Maximized;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            settings.Set("fenster", string.Join(";", b.X, b.Y, b.Width, b.Height, WindowState == FormWindowState.Maximized ? 1 : 0));
            base.OnFormClosing(e);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            PerformLayout();
            Invalidate(true);
        }

        // ------------------------------------------------------------ Layout

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (sidebar == null) return;
            int th = Theme.S(this, 52);
            var cs = ClientSize;
            titleBar.Bounds = new Rectangle(0, 0, cs.Width, th);
            int sw = sidebarHidden ? 0 : Math.Min(Theme.S(this, sidebarWidth), cs.Width / 2);
            sidebar.Visible = !sidebarHidden;
            splitter.Visible = !sidebarHidden;
            if (!sidebarHidden)
            {
                sidebar.Bounds = new Rectangle(0, th, sw, cs.Height - th);
                splitter.Bounds = new Rectangle(sw - Theme.S(this, 3), th, Theme.S(this, 6), cs.Height - th);
                splitter.BringToFront();
            }
            var content = new Rectangle(sw, th, cs.Width - sw, cs.Height - th);
            entry.Bounds = content;
            report.Bounds = content;
        }

        // ------------------------------------------------------------ Zustand

        private void SetMode(int m)
        {
            mode = Math.Clamp(m, 0, 1);
            settings.Set("modus", mode);
            if (titleBar.Mode.SelectedIndex != mode) titleBar.Mode.SelectedIndex = mode;
            ApplyMode();
        }

        private void ApplyMode()
        {
            entry.Visible = mode == 0;
            report.Visible = mode == 1;
            if (mode == 0) entry.RefreshData(); else report.RefreshData();
        }

        private void SetSelection(Selection s, bool fromSidebar)
        {
            if (!s.IsValid(ds)) s = Selection.All;
            selection = s;
            settings.Set("auswahl", s.Object);
            if (!fromSidebar) sidebar.SetSelectionSilently(s);
            entry.Show(s, year);
            report.Show(s, year, false);
            UpdateContext();
        }

        private void SetYear(int y)
        {
            if (y < 1900 || y > 2200 || y == year) return;
            year = y;
            settings.Set("jahr", year);
            entry.Show(selection, year);
            report.Show(selection, year, true);
        }

        private void ToggleSidebar()
        {
            sidebarHidden = !sidebarHidden;
            settings.Set("seitenleiste.ausgeblendet", sidebarHidden);
            titleBar.SidebarToggle.Active = !sidebarHidden;
            UpdateContext();
            PerformLayout();
            if (!sidebarHidden) sidebar.FocusList();
        }

        private void UpdateContext()
        {
            titleBar.SidebarToggle.Active = !sidebarHidden;
            titleBar.SidebarToggle.Invalidate();
            titleBar.ContextText = sidebarHidden ? selection.Title(ds) : "";
            Text = "Kostenstellen Plan-Ist – " + selection.Title(ds);
        }

        private void OnDataChanged()
        {
            if (!selection.IsValid(ds)) { selection = Selection.All; settings.Set("auswahl", "*"); }
            sidebar.Rebuild();
            sidebar.SetSelectionSilently(selection);
            entry.Show(selection, year);
            report.Show(selection, year, false);
            UpdateContext();
            if (ds.LastSaveError != null && ds.LastSaveError != lastSaveError)
            {
                lastSaveError = ds.LastSaveError;
                BeginInvoke(new Action(() => Dialogs.Message(this, "Speichern fehlgeschlagen",
                    "Die Datendatei konnte nicht gespeichert werden:\n" + ds.FilePath + "\n\n" + lastSaveError + "\n\nDie Änderung ist nur im Speicher. Bitte prüfe, ob die Datei geöffnet oder schreibgeschützt ist.", DialogIcon.Error)));
            }
            else if (ds.LastSaveError == null) lastSaveError = null;
        }

        // ------------------------------------------------------------ Tastenkürzel

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.D1: SetMode(0); return true;
                case Keys.Control | Keys.D2: SetMode(1); return true;
                case Keys.Control | Keys.NumPad1: SetMode(0); return true;
                case Keys.Control | Keys.NumPad2: SetMode(1); return true;
                case Keys.Control | Keys.I: ImportIst(); return true;
                case Keys.Control | Keys.E: ExportXlsx(); return true;
                case Keys.Control | Keys.N: NewCostCenter(PresetGroup()); return true;
                case Keys.Control | Keys.G: ManageGroups(); return true;
                case Keys.Control | Keys.B: ToggleSidebar(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ------------------------------------------------------------ Kostenstellen & Gruppen

        private string PresetGroup()
        {
            if (selection.Kind == SelKind.Group) return selection.Key;
            if (selection.Kind == SelKind.Cost) return ds.FindCostCenter(selection.Key)?.Group ?? "";
            return "";
        }

        private void NewCostCenter(string group)
        {
            using var d = new CostCenterDialog(ds, null, group);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            ds.AddCostCenter(d.Nr, d.NameValue, d.Group);
            SetSelection(Selection.Cost(d.Nr), false);
        }

        private void EditCostCenter(CostCenter k)
        {
            if (k == null) return;
            using var d = new CostCenterDialog(ds, k, null);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            bool wasSelected = selection.Kind == SelKind.Cost && selection.Key == k.Nr;
            ds.UpdateCostCenter(k, d.Nr, d.NameValue, d.Group);
            if (wasSelected) SetSelection(Selection.Cost(k.Nr), false);
        }

        private void DeleteCostCenter(CostCenter k)
        {
            if (k == null) return;
            int vals = ds.Values.Keys.Count(x => x.nr == k.Nr);
            int cm = ds.Comments.Count(c => c.Object == "K:" + k.Nr);
            string detail = vals == 0 && cm == 0 ? "Es sind keine Werte erfasst." :
                $"Dabei werden {vals} Monatswert{(vals == 1 ? "" : "e")}" + (cm > 0 ? $" und {cm} Kommentar{(cm == 1 ? "" : "e")}" : "") + " gelöscht. Das lässt sich nicht rückgängig machen.";
            if (!Dialogs.Confirm(this, $"Kostenstelle „{k.Display.Replace("  ", " ")}“ löschen?", detail, "Löschen", true)) return;
            ds.DeleteCostCenter(k);
        }

        private void RenameGroup(string g)
        {
            var n = GroupActions.Rename(this, ds, g);
            if (n != null && selection.Kind == SelKind.Group && selection.Key == g) SetSelection(Selection.Group(n), false);
        }

        private void ManageGroups()
        {
            using var d = new GroupsDialog(ds);
            d.ShowDialog(this);
        }

        private void DeleteSelected()
        {
            if (selection.Kind == SelKind.Cost) DeleteCostCenter(ds.FindCostCenter(selection.Key));
            else if (selection.Kind == SelKind.Group) GroupActions.Delete(this, ds, selection.Key);
        }

        private void ShowAddMenu()
        {
            var menu = new MacMenu();
            var g = PresetGroup();
            menu.Add(string.IsNullOrEmpty(g) ? "Neue Kostenstelle…" : $"Neue Kostenstelle in „{g}“…", () => NewCostCenter(g), "Strg+N");
            menu.Add("Neue Gruppe…", () => GroupActions.NewGroup(this, ds));
            menu.Sep();
            menu.Add("Gruppen verwalten…", ManageGroups, "Strg+G");
            menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(sidebar.AddButton, new Point(0, -menu.PreferredSize.Height - Theme.S(this, 4)));
        }

        private void ShowSidebarMenu(Sidebar.Entry en, Point screen)
        {
            var menu = new MacMenu();
            switch (en.Sel.Kind)
            {
                case SelKind.Cost:
                {
                    var k = ds.FindCostCenter(en.Sel.Key);
                    if (k == null) return;
                    menu.Add("Bearbeiten…", () => EditCostCenter(k), "Enter");
                    menu.Add("Löschen…", () => DeleteCostCenter(k), "Entf");
                    var assign = new ToolStripMenuItem("Gruppe zuordnen");
                    MacMenu.Style(assign.DropDown);
                    var none = new ToolStripMenuItem("Ohne Gruppe") { Checked = string.IsNullOrEmpty(k.Group) };
                    none.Click += (s, e) => ds.AssignGroup(k, "");
                    assign.DropDownItems.Add(none);
                    if (ds.Groups.Count > 0) assign.DropDownItems.Add(new ToolStripSeparator());
                    foreach (var g in ds.Groups)
                    {
                        var gi = new ToolStripMenuItem(g) { Checked = k.Group == g };
                        string gg = g;
                        gi.Click += (s, e) => ds.AssignGroup(k, gg);
                        assign.DropDownItems.Add(gi);
                    }
                    assign.DropDownItems.Add(new ToolStripSeparator());
                    var ng = new ToolStripMenuItem("Neue Gruppe…");
                    ng.Click += (s, e) => { var n = GroupActions.NewGroup(this, ds); if (n != null) ds.AssignGroup(k, n); };
                    assign.DropDownItems.Add(ng);
                    menu.Items.Add(assign);
                    menu.Sep();
                    if (!string.IsNullOrEmpty(k.Group)) menu.Add($"Neue Kostenstelle in „{k.Group}“…", () => NewCostCenter(k.Group));
                    else menu.Add("Neue Kostenstelle…", () => NewCostCenter(""), "Strg+N");
                    break;
                }
                case SelKind.Group:
                {
                    var g = en.Sel.Key;
                    menu.Add($"Neue Kostenstelle in „{g}“…", () => NewCostCenter(g), "Strg+N");
                    menu.Sep();
                    menu.Add("Gruppe umbenennen…", () => RenameGroup(g));
                    menu.Add("Gruppe löschen…", () => GroupActions.Delete(this, ds, g), "Entf");
                    menu.Sep();
                    menu.Add("Gruppen verwalten…", ManageGroups, "Strg+G");
                    break;
                }
                default:
                    menu.Add("Neue Kostenstelle…", () => NewCostCenter(""), "Strg+N");
                    menu.Add("Neue Gruppe…", () => GroupActions.NewGroup(this, ds));
                    menu.Sep();
                    menu.Add("Gruppen verwalten…", ManageGroups, "Strg+G");
                    break;
            }
            menu.Closed += (s, e) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(screen);
        }

        // ------------------------------------------------------------ Import / Export

        private void ImportIst()
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Ist-Werte importieren",
                Filter = "Excel oder CSV (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|Alle Dateien (*.*)|*.*",
                CheckFileExists = true,
            };
            var last = settings.Get("import.ordner");
            if (Directory.Exists(last)) ofd.InitialDirectory = last;
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            settings.Set("import.ordner", Path.GetDirectoryName(ofd.FileName));
            ImportResult res;
            try { res = Importer.Parse(ofd.FileName, ds); }
            catch (Exception ex)
            {
                Dialogs.Message(this, "Datei kann nicht gelesen werden", Path.GetFileName(ofd.FileName) + "\n\n" + ex.Message +
                    "\n\nErwartet werden die Spalten A Kostenstelle, B Monat, C Jahr, D Wert. Ist die Datei noch in Excel geöffnet?", DialogIcon.Error);
                return;
            }
            using var d = new ImportPreviewDialog(ds, res);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var ar = Importer.Apply(ds, res, d.CreateUnknown);
            var msg = $"{ar.Written} Ist-Werte übernommen" + (ar.Overwritten > 0 ? $" ({ar.Overwritten} ersetzt)" : "") + "." +
                      (ar.Created > 0 ? $"\n{ar.Created} Kostenstelle{(ar.Created == 1 ? "" : "n")} neu angelegt." : "") +
                      (ar.SkippedUnknown > 0 ? $"\n{ar.SkippedUnknown} Zeilen mit unbekannter Kostenstelle übersprungen." : "") +
                      (res.Errors.Count > 0 ? $"\n{res.Errors.Count} fehlerhafte Zeilen übersprungen." : "");
            Dialogs.Message(this, "Import abgeschlossen", msg);
        }

        private void ExportXlsx()
        {
            using var sfd = new SaveFileDialog
            {
                Title = "Plan- und Ist-Werte exportieren",
                Filter = "Excel-Arbeitsmappe (*.xlsx)|*.xlsx",
                FileName = "Kostenstellen PlanIst " + DateTime.Today.ToString("yyyy-MM-dd") + ".xlsx",
                OverwritePrompt = true,
            };
            var last = settings.Get("export.ordner");
            if (Directory.Exists(last)) sfd.InitialDirectory = last;
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            settings.Set("export.ordner", Path.GetDirectoryName(sfd.FileName));
            try
            {
                var (n, k) = Exporter.Export(ds, sfd.FileName);
                using var d = new SimpleDialog("Export abgeschlossen", $"{n} Monatswerte von {k} Kostenstellen exportiert:\n{sfd.FileName}", DialogIcon.App);
                var open = d.AddButtonPublic("Öffnen", DialogResult.Yes);
                d.AddButtonPublic("Fertig", DialogResult.OK, ButtonStyle.Primary);
                if (d.ShowDialog(this) == DialogResult.Yes)
                    Process.Start(new ProcessStartInfo(sfd.FileName) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Dialogs.Message(this, "Export fehlgeschlagen", ex.Message + "\n\nIst die Datei noch in Excel geöffnet?", DialogIcon.Error);
            }
        }
    }

    /// <summary>Ziehbare Trennlinie zwischen Seitenleiste und Inhalt.</summary>
    public sealed class SplitterBar : Control
    {
        public event Action<int> Dragged;
        public event Action DragEnded;
        private int startX;
        private bool drag;

        public SplitterBar()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.SizeWE;
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { drag = true; startX = Cursor.Position.X; Capture = true; } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!drag) return;
            int x = Cursor.Position.X;
            if (x != startX) { Dragged?.Invoke(x - startX); startX = x; }
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (drag) { drag = false; Capture = false; DragEnded?.Invoke(); } }
        protected override void OnPaint(PaintEventArgs e) { }
    }
}
