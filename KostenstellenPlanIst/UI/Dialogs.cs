using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using PlanIst.IO;
using PlanIst.Model;

namespace PlanIst.UI
{
    public static class Dialogs
    {
        public static void Message(IWin32Window owner, string title, string text, DialogIcon icon = DialogIcon.App)
        {
            using var d = new SimpleDialog(title, text, icon);
            d.AddButtonPublic("OK", DialogResult.OK, ButtonStyle.Primary);
            d.ShowDialog(owner);
        }

        public static bool Confirm(IWin32Window owner, string title, string text, string okText = "OK", bool danger = false)
        {
            using var d = new SimpleDialog(title, text, danger ? DialogIcon.Warning : DialogIcon.App);
            d.AddButtonPublic("Abbrechen", DialogResult.Cancel);
            d.AddButtonPublic(okText, DialogResult.OK, danger ? ButtonStyle.Danger : ButtonStyle.Primary);
            return d.ShowDialog(owner) == DialogResult.OK;
        }

        public static string Input(IWin32Window owner, string title, string label, string initial, Func<string, string> validate = null, string okText = "OK")
        {
            using var d = new InputDialog(title, label, initial, validate, okText);
            return d.ShowDialog(owner) == DialogResult.OK ? d.Value : null;
        }
    }

    public sealed class SimpleDialog : DialogBase
    {
        public SimpleDialog(string title, string text, DialogIcon icon)
        {
            TitleText = title;
            MessageText = text;
            Icon2 = icon;
            DialogWidth = 420;
        }
        public MacButton AddButtonPublic(string t, DialogResult r, ButtonStyle s = ButtonStyle.Normal) => AddButton(t, r, s);
    }

    public sealed class InputDialog : DialogBase
    {
        private readonly MacTextBox box = new MacTextBox();
        private readonly MacLabel error;
        private readonly Func<string, string> validate;
        public string Value => box.Text.Trim();

        public InputDialog(string title, string label, string initial, Func<string, string> validate, string okText)
        {
            TitleText = title;
            this.validate = validate;
            DialogWidth = 420;
            LabelWidth = 90;
            box.Text = initial ?? "";
            AddRow(label, box);
            error = AddNote("", 6, Theme.Danger);
            AddButton("Abbrechen", DialogResult.Cancel);
            var ok = AddButton(okText, DialogResult.None, ButtonStyle.Primary);
            ok.Click += (s, e) =>
            {
                var msg = Value == "" ? "Bitte einen Wert eingeben." : validate?.Invoke(Value);
                if (msg != null) { error.Text = msg; Relayout(); box.Box.Focus(); return; }
                DialogResult = DialogResult.OK;
            };
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); box.Box.Focus(); box.Box.SelectAll(); }
    }

    /// <summary>Kostenstelle anlegen oder bearbeiten.</summary>
    public sealed class CostCenterDialog : DialogBase
    {
        private readonly MacTextBox nr = new MacTextBox(), name = new MacTextBox();
        private readonly PopupButton group = new PopupButton();
        private readonly MacLabel error;
        private readonly DataStore ds;
        private readonly CostCenter existing;

        public string Nr => nr.Text.Trim();
        public string NameValue => name.Text.Trim();
        public string Group => group.SelectedValue as string ?? "";

        public CostCenterDialog(DataStore ds, CostCenter existing, string presetGroup)
        {
            this.ds = ds; this.existing = existing;
            TitleText = existing == null ? (string.IsNullOrEmpty(presetGroup) ? "Neue Kostenstelle" : $"Neue Kostenstelle in „{presetGroup}“") : "Kostenstelle bearbeiten";
            DialogWidth = 460;
            LabelWidth = 100;
            nr.Text = existing?.Nr ?? SuggestNr();
            name.Text = existing?.Name ?? "";
            var items = new List<PopupItem> { new PopupItem { Text = "Ohne Gruppe", Value = "" } };
            if (ds.Groups.Count > 0) items.Add(PopupItem.Sep());
            items.AddRange(ds.Groups.Select(g => new PopupItem { Text = g, Value = g }));
            group.Items = items;
            group.SetValueSilently(existing?.Group ?? presetGroup ?? "");
            if (group.SelectedIndex < 0) group.SetValueSilently("");
            AddRow("Nummer:", nr, 30, 160);
            AddRow("Name:", name);
            AddRow("Gruppe:", group);
            error = AddNote("", 6, Theme.Danger);
            AddButton("Abbrechen", DialogResult.Cancel);
            var ok = AddButton(existing == null ? "Anlegen" : "Sichern", DialogResult.None, ButtonStyle.Primary);
            ok.Click += (s, e) =>
            {
                string msg = null;
                if (Nr == "") msg = "Bitte eine Nummer eingeben.";
                else if (Nr.Contains('\t')) msg = "Die Nummer darf keinen Tabulator enthalten.";
                else if ((existing == null || existing.Nr != Nr) && ds.FindCostCenter(Nr) != null) msg = $"Die Kostenstelle {Nr} gibt es schon.";
                if (msg != null) { error.Text = msg; Relayout(); nr.Box.Focus(); return; }
                DialogResult = DialogResult.OK;
            };
        }

        private string SuggestNr()
        {
            long max = 0;
            foreach (var k in ds.CostCenters) if (long.TryParse(k.Nr, out var l)) max = Math.Max(max, l);
            return max > 0 ? (max + 1).ToString() : "";
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (existing == null && nr.Text != "") { name.Box.Focus(); }
            else { nr.Box.Focus(); nr.Box.SelectAll(); }
        }
    }

    /// <summary>Gruppen verwalten (Strg+G).</summary>
    public sealed class GroupsDialog : DialogBase
    {
        private readonly DataStore ds;
        private readonly ListPanel list = new ListPanel { Selectable = true, EmptyText = "Noch keine Gruppen" };
        private readonly MacButton rename, delete, up, down;

        public GroupsDialog(DataStore ds)
        {
            this.ds = ds;
            TitleText = "Gruppen verwalten";
            MessageText = "Beim Löschen einer Gruppe bleiben ihre Kostenstellen erhalten und haben danach keine Gruppe.";
            DialogWidth = 480;
            list.Columns.Add(new ListPanel.Column { Title = "Gruppe" });
            list.Columns.Add(new ListPanel.Column { Title = "Kostenstellen", Width = 100, Right = true });
            AddFull(list, 240, 12);
            var add = AddButton("Neue Gruppe…", DialogResult.None, ButtonStyle.Normal, true);
            rename = AddButton("Umbenennen…", DialogResult.None, ButtonStyle.Normal, true);
            delete = AddButton("Löschen…", DialogResult.None, ButtonStyle.Normal, true);
            up = AddButton("↑", DialogResult.None, ButtonStyle.Normal, true);
            down = AddButton("↓", DialogResult.None, ButtonStyle.Normal, true);
            AddButton("Fertig", DialogResult.OK, ButtonStyle.Primary);
            add.Click += (s, e) => { var n = GroupActions.NewGroup(this, ds); if (n != null) Fill(n); };
            rename.Click += (s, e) => { var g = Sel; if (g != null) { var n = GroupActions.Rename(this, ds, g); if (n != null) Fill(n); } };
            delete.Click += (s, e) => { var g = Sel; if (g != null && GroupActions.Delete(this, ds, g)) Fill(null); };
            up.Click += (s, e) => { var g = Sel; if (g != null) { ds.MoveGroup(g, -1); Fill(g); } };
            down.Click += (s, e) => { var g = Sel; if (g != null) { ds.MoveGroup(g, 1); Fill(g); } };
            list.ItemActivated += (s, e) => rename.PerformClick();
            list.SelectedIndexChanged += (s, e) => UpdateButtons();
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) delete.PerformClick(); };
            Fill(ds.Groups.FirstOrDefault());
        }

        protected override void DoLayoutDialog()
        {
            base.DoLayoutDialog();
            // ↑/↓ schmal
            foreach (var b in new[] { up, down })
                b.Width = S(36);
            int x = up.Left;
            up.Left = x; down.Left = x + S(42);
        }

        private string Sel => list.SelectedIndex >= 0 && list.SelectedIndex < ds.Groups.Count ? ds.Groups[list.SelectedIndex] : null;

        private void Fill(string select)
        {
            list.SetRows(ds.Groups.Select(g => new[] { g, ds.InGroup(g).Count().ToString() }));
            list.SelectedIndex = select == null ? Math.Min(list.SelectedIndex, ds.Groups.Count - 1) : ds.Groups.IndexOf(select);
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool has = Sel != null;
            rename.Enabled = delete.Enabled = has;
            up.Enabled = has && list.SelectedIndex > 0;
            down.Enabled = has && list.SelectedIndex < ds.Groups.Count - 1;
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); list.Focus(); }
    }

    /// <summary>Gemeinsame Gruppenaktionen (Seitenleiste und Gruppen-Dialog).</summary>
    public static class GroupActions
    {
        public static string NewGroup(IWin32Window owner, DataStore ds)
        {
            var n = Dialogs.Input(owner, "Neue Gruppe", "Name:", "", v => v.Contains('\t') ? "Kein Tabulator erlaubt." : ds.Groups.Contains(v) ? $"Die Gruppe „{v}“ gibt es schon." : null, "Anlegen");
            if (n == null) return null;
            ds.AddGroup(n);
            return n;
        }

        public static string Rename(IWin32Window owner, DataStore ds, string g)
        {
            var n = Dialogs.Input(owner, $"Gruppe „{g}“ umbenennen", "Name:", g, v => v.Contains('\t') ? "Kein Tabulator erlaubt." : v != g && ds.Groups.Contains(v) ? $"Die Gruppe „{v}“ gibt es schon." : null, "Umbenennen");
            if (n == null || n == g) return null;
            ds.RenameGroup(g, n);
            return n;
        }

        public static bool Delete(IWin32Window owner, DataStore ds, string g)
        {
            int n = ds.InGroup(g).Count();
            var text = n == 0 ? "Die Gruppe ist leer." : $"Die {n} Kostenstelle{(n == 1 ? "" : "n")} der Gruppe {(n == 1 ? "bleibt" : "bleiben")} erhalten und {(n == 1 ? "hat" : "haben")} danach keine Gruppe.";
            if (!Dialogs.Confirm(owner, $"Gruppe „{g}“ löschen?", text, "Löschen", true)) return false;
            ds.DeleteGroup(g);
            return true;
        }
    }

    /// <summary>Jahresplan verteilen: gleichmäßig oder anteilig nach Vorjahres-Ist.</summary>
    public sealed class DistributeDialog : DialogBase
    {
        private readonly MacTextBox amount = new MacTextBox();
        private readonly SegmentedControl mode = new SegmentedControl { Items = new[] { "gleichmäßig", "nach Vorjahres-Ist" } };
        private readonly MacLabel preview, error;
        private readonly double[] py;
        private readonly double pySum;
        public double[] Result { get; private set; }

        public DistributeDialog(string who, int year, double currentPlan, double[] priorIst)
        {
            py = priorIst;
            pySum = priorIst.Skip(1).Sum();
            TitleText = "Jahresplan verteilen";
            MessageText = $"{who}, {year}: Der Jahresbetrag wird auf die 12 Monate verteilt. Vorhandene Planwerte werden ersetzt.";
            DialogWidth = 480;
            LabelWidth = 110;
            amount.Text = currentPlan != 0 ? Fmt.Euro(currentPlan) : "";
            amount.RightAlign = true;
            AddRow("Jahresbetrag:", amount, 30, 180);
            AddRow("Verteilung:", mode, 28, 300);
            preview = AddNote("");
            error = AddNote("", 4, Theme.Danger);
            AddButton("Abbrechen", DialogResult.Cancel);
            var ok = AddButton("Verteilen", DialogResult.None, ButtonStyle.Primary);
            mode.SelectedIndexChanged += (s, e) => UpdatePreview();
            amount.Box.TextChanged += (s, e) => UpdatePreview();
            ok.Click += (s, e) =>
            {
                if (!Compute(out var msg)) { error.Text = msg; Relayout(); return; }
                DialogResult = DialogResult.OK;
            };
            UpdatePreview();
        }

        private bool Compute(out string msg)
        {
            msg = null;
            if (!Fmt.TryParseNumber(amount.Text, out var total)) { msg = "Bitte einen gültigen Betrag eingeben."; return false; }
            if (mode.SelectedIndex == 1 && Math.Abs(pySum) < 1e-9) { msg = "Im Vorjahr gibt es kein Ist – bitte gleichmäßig verteilen."; return false; }
            var r = new double[13];
            double acc = 0;
            for (int m = 1; m <= 12; m++)
            {
                double share = mode.SelectedIndex == 0 ? 1 / 12.0 : py[m] / pySum;
                r[m] = m < 12 ? Math.Round(total * share, 2) : Math.Round(total - acc, 2);
                acc += r[m];
            }
            Result = r;
            return true;
        }

        private void UpdatePreview()
        {
            error.Text = "";
            if (Compute(out var msg))
                preview.Text = "Vorschau: " + string.Join("  ", Enumerable.Range(1, 12).Select(m => Fmt.MonthShort[m] + " " + Fmt.Euro(Result[m])));
            else preview.Text = mode.SelectedIndex == 1 && Math.Abs(pySum) < 1e-9 ? "Kein Vorjahres-Ist vorhanden." : "";
            Relayout();
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); amount.Box.Focus(); amount.Box.SelectAll(); }
    }

    /// <summary>Plan aus Vorjahres-Ist, wahlweise mit prozentualer Veränderung.</summary>
    public sealed class PlanFromPyDialog : DialogBase
    {
        private readonly MacTextBox pct = new MacTextBox();
        private readonly MacLabel preview, error;
        private readonly double pySum;
        private readonly int pyMonths;
        public double Percent { get; private set; }

        public PlanFromPyDialog(string who, int year, double priorSum, int priorMonths, int costCenters)
        {
            pySum = priorSum; pyMonths = priorMonths;
            TitleText = "Plan aus Vorjahres-Ist";
            MessageText = $"{who}: Das Ist {year - 1} wird als Plan {year} übernommen" + (costCenters > 1 ? $" (für {costCenters} Kostenstellen)" : "") +
                          ". Monate ohne Vorjahres-Ist bleiben unverändert.";
            DialogWidth = 470;
            LabelWidth = 110;
            pct.Text = "0";
            pct.RightAlign = true;
            AddRow("Veränderung %:", pct, 30, 110);
            preview = AddNote("");
            error = AddNote("", 4, Theme.Danger);
            AddButton("Abbrechen", DialogResult.Cancel);
            var ok = AddButton("Übernehmen", DialogResult.None, ButtonStyle.Primary);
            pct.Box.TextChanged += (s, e) => UpdatePreview();
            ok.Click += (s, e) =>
            {
                if (pyMonths == 0) { error.Text = "Im Vorjahr gibt es kein Ist."; Relayout(); return; }
                if (!Fmt.TryParseNumber(pct.Text.Replace("%", ""), out var p)) { error.Text = "Bitte eine Zahl eingeben, z. B. 3 oder −2,5."; Relayout(); return; }
                Percent = p;
                DialogResult = DialogResult.OK;
            };
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            error.Text = "";
            if (pyMonths == 0) preview.Text = "Im Vorjahr gibt es kein Ist.";
            else if (Fmt.TryParseNumber(pct.Text.Replace("%", ""), out var p))
                preview.Text = $"Ist Vorjahr: {Fmt.Euro(pySum)} EUR in {pyMonths} Monat{(pyMonths == 1 ? "" : "en")}  →  Plan: {Fmt.Euro(pySum * (1 + p / 100))} EUR";
            else preview.Text = "";
            Relayout();
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); pct.Box.Focus(); pct.Box.SelectAll(); }
    }

    /// <summary>Kommentar bearbeiten.</summary>
    public sealed class CommentDialog : DialogBase
    {
        private readonly MacTextBox box = new MacTextBox(true);
        public string Value => box.Text.Trim();
        public bool ResetMarker { get; private set; }

        public CommentDialog(string what, Comment existing)
        {
            TitleText = existing == null ? "Kommentar hinzufügen" : "Kommentar bearbeiten";
            MessageText = what;
            DialogWidth = 500;
            box.Text = existing?.Text?.Replace("\n", Environment.NewLine) ?? "";
            AddFull(box, 110, 12);
            AddNote("Die Kommentarmarke lässt sich in der Grafik mit der Maus verschieben.", 6);
            if (existing != null)
            {
                var del = AddButton("Löschen", DialogResult.None, ButtonStyle.Normal, true);
                del.Click += (s, e) => { box.Text = ""; DialogResult = DialogResult.OK; };
                if (existing.HasOffset)
                {
                    var reset = AddButton("Marke an Standardposition", DialogResult.None, ButtonStyle.Normal, true);
                    reset.Click += (s, e) => { ResetMarker = true; DialogResult = DialogResult.OK; };
                }
            }
            AddButton("Abbrechen", DialogResult.Cancel);
            AddButton("Sichern", DialogResult.OK, ButtonStyle.Primary);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter)) { DialogResult = DialogResult.OK; return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); box.Box.Focus(); box.Box.SelectionStart = box.Box.TextLength; }
    }

    /// <summary>Vorschau vor dem Import: Zeilen, addierte Zeilen und Fehler.</summary>
    public sealed class ImportPreviewDialog : DialogBase
    {
        private readonly ImportResult res;
        private readonly DataStore ds;
        private readonly SegmentedControl tabs;
        private readonly ListPanel list = new ListPanel();
        private readonly MacCheckBox create = new MacCheckBox();
        private readonly MacLabel info;
        private readonly MacButton ok;
        public bool CreateUnknown => create.Checked;

        public ImportPreviewDialog(DataStore ds, ImportResult res)
        {
            this.ds = ds; this.res = res;
            TitleText = res.ValueName + " importieren";
            MessageText = System.IO.Path.GetFileName(res.Source);
            DialogWidth = 680;
            tabs = new SegmentedControl
            {
                Items = new[] { $"Werte ({res.Groups.Count})", $"Addiert ({res.MergedRows})", $"Fehler ({res.Errors.Count})" }
            };
            AddFull(tabs, 28, 12).Width = 0;
            AddFull(list, 280, 10);
            info = AddNote("", 10);
            create.Text = $"Unbekannte Kostenstellen anlegen ({res.UnknownNrs.Count}: {Shorten(string.Join(", ", res.UnknownNrs))})";
            create.Visible = res.UnknownNrs.Count > 0;
            AddFull(create, 24, 8);
            AddButton("Abbrechen", DialogResult.Cancel);
            ok = AddButton("Übernehmen", DialogResult.OK, ButtonStyle.Primary);
            tabs.SelectedIndexChanged += (s, e) => FillList();
            create.CheckedChanged += (s, e) => UpdateInfo();
            if (res.Groups.Count == 0 && res.Errors.Count > 0) tabs.SelectedIndex = 2;
            FillList();
            UpdateInfo();
        }

        private static string Shorten(string s) => s.Length > 60 ? s.Substring(0, 57) + "…" : s;

        protected override void DoLayoutDialog()
        {
            base.DoLayoutDialog();
            tabs.Width = Math.Min(tabs.Width, tabs.PreferredWidth + S(20));
        }

        private void FillList()
        {
            list.Columns.Clear();
            switch (tabs.SelectedIndex)
            {
                case 0:
                    list.Columns.Add(new ListPanel.Column { Title = "Kostenstelle", Width = 200 });
                    list.Columns.Add(new ListPanel.Column { Title = "Monat", Width = 90 });
                    list.Columns.Add(new ListPanel.Column { Title = "Jahr", Width = 60 });
                    if (res.HasPlan) list.Columns.Add(new ListPanel.Column { Title = "Plan", Width = 95, Right = true });
                    list.Columns.Add(new ListPanel.Column { Title = "Ist", Width = 95, Right = true });
                    list.Columns.Add(new ListPanel.Column { Title = "Hinweis" });
                    list.EmptyText = "Keine gültigen Zeilen";
                    // Änderungen zuerst, damit sie bei einer großen Datei nicht untergehen
                    var ordered = res.Groups.OrderBy(g => g.Changes(ds) ? 0 : 1).ToList();
                    list.SetRows(ordered.Select(g =>
                    {
                        var cells = new List<string> { ds.FindCostCenter(g.Nr)?.Display ?? g.Nr, Fmt.MonthLong[g.Month], g.Year.ToString() };
                        if (res.HasPlan) cells.Add(Fmt.Euro(g.Plan));
                        cells.Add(Fmt.Euro(g.Ist));
                        cells.Add(g.Hint(ds));
                        return cells.ToArray();
                    }), ordered.Select(g => ds.FindCostCenter(g.Nr) == null || !g.Changes(ds) ? (Color?)Theme.SecondaryText : null));
                    break;
                case 1:
                    list.Columns.Add(new ListPanel.Column { Title = "Zeile", Width = 60, Right = true });
                    list.Columns.Add(new ListPanel.Column { Title = "Kostenstelle", Width = 180 });
                    list.Columns.Add(new ListPanel.Column { Title = "Monat", Width = 90 });
                    list.Columns.Add(new ListPanel.Column { Title = "Jahr", Width = 60 });
                    if (res.HasPlan) list.Columns.Add(new ListPanel.Column { Title = "Plan", Width = 95, Right = true });
                    list.Columns.Add(new ListPanel.Column { Title = "Ist", Width = 95, Right = true });
                    list.Columns.Add(new ListPanel.Column { Title = "Summe" });
                    list.EmptyText = "Keine doppelten Kombinationen";
                    var rowsByLine = res.Rows.ToDictionary(r => r.Line);
                    list.SetRows(res.Groups.Where(g => g.Merged).SelectMany(g => g.Lines.Select(l =>
                    {
                        var cells = new List<string> { l.ToString(), g.Nr, Fmt.MonthLong[g.Month], g.Year.ToString() };
                        if (res.HasPlan) cells.Add(Fmt.Euro(rowsByLine[l].Plan));
                        cells.Add(Fmt.Euro(rowsByLine[l].Ist));
                        cells.Add("= " + g.SumText);
                        return cells.ToArray();
                    })));
                    break;
                default:
                    list.Columns.Add(new ListPanel.Column { Title = "Zeile", Width = 60, Right = true });
                    list.Columns.Add(new ListPanel.Column { Title = "Fehler" });
                    list.EmptyText = "Keine Fehler";
                    list.SetRows(res.Errors.Select(e => new[] { e.Line.ToString(), e.Message }), res.Errors.Select(_ => (Color?)Theme.Danger));
                    break;
            }
        }

        private void UpdateInfo()
        {
            int unknownRows = res.Groups.Where(g => ds.FindCostCenter(g.Nr) == null).Sum(g => g.Lines.Count);
            var usable = res.Groups.Where(g => ds.FindCostCenter(g.Nr) != null || create.Checked).ToList();
            int plan = usable.Count(g => g.PlanChanges(ds)), ist = usable.Count(g => g.IstChanges(ds)), same = usable.Count(g => !g.Changes(ds));
            var parts = new List<string>
            {
                $"{res.Rows.Count} gültige Zeilen{(res.HeaderSkipped ? " (Kopfzeile übersprungen)" : "")}",
                $"{res.MergedRows} Zeilen zu {res.MergedGroups} Werten addiert",
                $"{res.Errors.Count} fehlerhafte Zeilen werden übersprungen",
            };
            if (unknownRows > 0 && !create.Checked) parts.Add($"{unknownRows} Zeilen mit unbekannter Kostenstelle werden übersprungen");
            info.Text = string.Join(" · ", parts) + ".\n" + (plan + ist == 0 ? "Alle Werte sind schon gespeichert, es gibt nichts zu übernehmen."
                : $"Geändert werden {(res.HasPlan ? $"{plan} Plan- und {ist} Ist-Werte" : $"{ist} Ist-Werte")}; {same} Monate sind schon gleich.") +
                (res.HasPlan ? " Leere Zellen ändern nichts." : "");
            ok.Enabled = plan + ist > 0;
            Relayout();
        }
    }
}
