using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using PlanIst.IO;
using PlanIst.Model;
using PlanIst.Report;
using PlanIst.Storage;

namespace PlanIst
{
    internal static class Program
    {
        [DllImport("kernel32.dll")] private static extern bool AttachConsole(int pid);

        [STAThread]
        private static int Main(string[] args)
        {
            Thread.CurrentThread.CurrentCulture = Fmt.De;
            Thread.CurrentThread.CurrentUICulture = Fmt.De;

            bool install = args.Any(a => a.Equals("--install", StringComparison.OrdinalIgnoreCase)) || (args.Length == 0 && UI.Installer.IsSetupExe);
            bool uninstall = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
            if (install || uninstall)
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetColorMode(SystemColorMode.Classic);
                return uninstall ? UI.Installer.RunUninstall() : UI.Installer.RunInstall(args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase)));
            }

            var opts = CliArgs.Parse(args, out var error);
            if (error != null) return CliFail(error, opts);

            string dataPath = opts.DataFile ?? SqliteStorage.DefaultPath;
            if (opts.IsCli) return RunCli(opts, dataPath);

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetColorMode(SystemColorMode.Classic);
            DataStore ds;
            try { ds = SqliteStorage.Open(opts.DataFile); }
            catch (Exception ex)
            {
                UI.Dialogs.Message(null, "Daten können nicht gelesen werden", dataPath + "\n\n" + ex.Message, UI.DialogIcon.Error);
                return 2;
            }
            Application.Run(new UI.MainForm(ds, new Settings(dataPath)));
            return 0;
        }

        private static int CliFail(string msg, CliArgs o)
        {
            Write(o, "Fehler: " + msg);
            return 1;
        }

        private static readonly StringBuilder log = new StringBuilder();
        private static bool consoleAttached;

        private static void Write(CliArgs o, string s)
        {
            log.AppendLine(s);
            try
            {
                if (!consoleAttached) { consoleAttached = true; AttachConsole(-1); }
                Console.Out.WriteLine(s);
                Console.Out.Flush();
            }
            catch { }
        }

        private static int RunCli(CliArgs o, string dataPath)
        {
            int rc = 0;
            try
            {
                if (o.Import != null && !File.Exists(o.Import)) return CliFail("Importdatei nicht gefunden: " + o.Import, o);
                var ds = SqliteStorage.Open(o.DataFile);
                var settings = new Settings(dataPath) { ReadOnly = true };

                if (o.Import != null)
                {
                    var res = Importer.Parse(o.Import, ds);
                    var ar = Importer.Apply(ds, res, o.Create);
                    if (ds.LastSaveError != null) { Write(o, "Fehler beim Speichern: " + ds.LastSaveError); rc = 3; }
                    var rep = Importer.Report(res, ar, o.Create);
                    if (o.ReportFile != null) File.WriteAllText(o.ReportFile, rep, new UTF8Encoding(true));
                    Write(o, rep.TrimEnd());
                    if (res.Errors.Count > 0 && rc == 0) rc = 4;
                }

                if (o.Export != null)
                {
                    var (n, k) = Exporter.Export(ds, o.Export);
                    Write(o, $"Exportiert: {n} Werte, {k} Kostenstellen → {o.Export}");
                }

                if (o.Png != null)
                {
                    var ro = new ReportOptions
                    {
                        View = (ReportView)Math.Clamp(o.View ?? settings.GetInt("auswertung.ansicht", 0), 0, 2),
                        Unit = (Unit)Math.Clamp(o.Unit ?? settings.GetInt("auswertung.einheit", 1), 0, 2),
                        Costs = o.Costs ?? settings.GetBool("auswertung.kosten", true),
                        Kpis = o.Kpis ?? settings.GetBool("auswertung.kennzahlen", true),
                        ByGroups = o.ByGroups ?? settings.GetBool("auswertung.gruppen", false),
                        Page = Math.Max(0, (o.Page ?? 1) - 1),
                    };
                    var sel = Selection.All;
                    if (o.Kst != null)
                    {
                        sel = o.Kst == "*" || o.Kst.StartsWith("G:") || o.Kst == "U" || o.Kst.StartsWith("K:") ? Selection.FromObject(o.Kst) : Selection.Cost(o.Kst);
                        if (!sel.IsValid(ds)) return CliFail("Unbekannte Kostenstelle oder Gruppe: " + o.Kst, o);
                    }
                    ro.Sel = sel;
                    var years = ds.Years().ToList();
                    ro.Year = o.Year ?? (years.Contains(DateTime.Today.Year) || years.Count == 0 ? DateTime.Today.Year : years.Last());
                    ro.UpTo = o.UpTo ?? ReportRenderer.DefaultUpTo(ds, sel, ro.Year);
                    SavePng(ds, ro, o.Png, o.Width, o.Height, o.Scale, out var pages);
                    Write(o, $"PNG gesichert: {o.Png} (Ansicht {(int)ro.View}, {sel.Title(ds)}, {ro.Year}, bis {Fmt.MonthShort[Math.Max(0, ro.UpTo)]}{(pages > 1 ? $", Seite {ro.Page + 1} von {pages}" : "")})");
                }
            }
            catch (Exception ex)
            {
                Write(o, "Fehler: " + ex.Message);
                rc = 2;
            }
            return rc;
        }

        public static void SavePng(DataStore ds, ReportOptions ro, string path, int width, int height, float scale, out int pages)
        {
            int pw = (int)Math.Round(width * scale), ph = (int)Math.Round(height * scale);
            using var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
            bmp.SetResolution(96 * scale, 96 * scale);
            using (var g = Graphics.FromImage(bmp))
            {
                var r = ReportRenderer.Render(g, new RectangleF(0, 0, pw, ph), scale, ds, ro);
                pages = r.PageCount;
            }
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            bmp.Save(path, ImageFormat.Png);
        }
    }

    /// <summary>Kommandozeile: PlanIst.exe [datendatei] --import ist.xlsx [--report bericht.txt] | --export ausgabe.xlsx | --png bild.png --view 0|1|2 [--year 2026] [--kst n] [--page n]</summary>
    internal sealed class CliArgs
    {
        public string DataFile, Import, ReportFile, Export, Png, Kst;
        public bool Create;
        public int? View, Year, Page, UpTo, Unit;
        public bool? Costs, Kpis, ByGroups;
        public int Width = 1400, Height = 900;
        public float Scale = 1.5f;
        public bool IsCli => Import != null || Export != null || Png != null;

        public static CliArgs Parse(string[] args, out string error)
        {
            var o = new CliArgs();
            error = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next()
                {
                    if (i + 1 >= args.Length) throw new ArgumentException("Wert fehlt für " + a);
                    return args[++i];
                }
                int NextInt()
                {
                    var s = Next();
                    if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) throw new ArgumentException($"Zahl erwartet für {a}: {s}");
                    return v;
                }
                try
                {
                    switch (a.ToLowerInvariant())
                    {
                        case "--import": o.Import = Next(); break;
                        case "--report": o.ReportFile = Next(); break;
                        case "--create": o.Create = true; break;
                        case "--export": o.Export = Next(); break;
                        case "--png": o.Png = Next(); break;
                        case "--view": o.View = NextInt(); break;
                        case "--year": o.Year = NextInt(); break;
                        case "--kst": o.Kst = Next(); break;
                        case "--page": o.Page = NextInt(); break;
                        case "--bis":
                        case "--upto": o.UpTo = Math.Clamp(NextInt(), 0, 12); break;
                        case "--unit":
                            var u = Next().ToUpperInvariant().Replace(".", "").Replace(" ", "");
                            o.Unit = u == "EUR" || u == "0" ? 0 : u == "TEUR" || u == "1" ? 1 : u == "MIOEUR" || u == "MIO" || u == "2" ? 2 : throw new ArgumentException("Einheit: EUR, TEUR oder Mio");
                            break;
                        case "--kosten": o.Costs = true; break;
                        case "--keine-kosten": o.Costs = false; break;
                        case "--kennzahlen": o.Kpis = true; break;
                        case "--keine-kennzahlen": o.Kpis = false; break;
                        case "--gruppen": o.ByGroups = true; break;
                        case "--width": o.Width = Math.Clamp(NextInt(), 400, 8000); break;
                        case "--height": o.Height = Math.Clamp(NextInt(), 300, 8000); break;
                        case "--scale":
                            var sc = Next();
                            if (!float.TryParse(sc, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) || f < 0.5f || f > 4) throw new ArgumentException("--scale 0.5 bis 4");
                            o.Scale = f;
                            break;
                        default:
                            if (a.StartsWith("--")) throw new ArgumentException("Unbekannte Option: " + a);
                            if (o.DataFile != null) throw new ArgumentException("Mehr als eine Datendatei angegeben: " + a);
                            o.DataFile = a;
                            break;
                    }
                }
                catch (ArgumentException ex) { error = ex.Message; return o; }
            }
            return o;
        }
    }
}
