using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;
using PlanIst.Model;
using PlanIst.Storage;

namespace PlanIst.UI
{
    /// <summary>
    /// Installationsprogramm: Die Setup-EXE ist die App selbst (self-contained gebaut).
    /// Sie kopiert sich nach %LOCALAPPDATA%\Programs\Kostenstellen PlanIst, legt Verknüpfungen
    /// und einen Eintrag unter „Apps &amp; Features“ an. Deinstallieren mit --uninstall.
    /// </summary>
    public static class Installer
    {
        public const string AppName = "Kostenstellen PlanIst";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KostenstellenPlanIst";

        public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
        public static string InstalledExe => Path.Combine(InstallDir, AppName + ".exe");
        private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
        private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

        /// <summary>Setup-Modus, wenn die EXE „Setup“ im Namen trägt oder --install übergeben wird.</summary>
        public static bool IsSetupExe =>
            Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0;

        public static int RunInstall(bool quiet = false)
        {
            using var d = new InstallDialog();
            if (!quiet && d.ShowDialog() != DialogResult.OK) return 1;
            try
            {
                if (OtherInstanceRunning())
                {
                    if (!quiet) Dialogs.Message(null, "Kostenstellen PlanIst läuft noch", "Bitte die App schließen und die Installation erneut starten.", DialogIcon.Warning);
                    return 3;
                }
                Directory.CreateDirectory(InstallDir);
                var src = Environment.ProcessPath;
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase))
                {
                    var tmp = InstalledExe + ".neu";
                    if (File.Exists(tmp)) File.SetAttributes(tmp, FileAttributes.Normal);
                    File.Copy(src, tmp, true);
                    // Aus einer ZIP-Datei kann die EXE schreibgeschützt kommen; sonst scheitert das nächste Aktualisieren
                    File.SetAttributes(tmp, FileAttributes.Normal);
                    if (File.Exists(InstalledExe))
                    {
                        File.SetAttributes(InstalledExe, FileAttributes.Normal);
                        File.Delete(InstalledExe);
                    }
                    File.Move(tmp, InstalledExe);
                }
                if (d.Desktop) CreateShortcut(DesktopLink, InstalledExe);
                if (d.StartMenu) CreateShortcut(StartMenuLink, InstalledExe);
                RegisterUninstall();
                Directory.CreateDirectory(SqliteStorage.DefaultFolder);

                var msg = "Die App ist installiert in\n" + InstallDir +
                          (d.Desktop ? "\n\nAuf dem Desktop liegt die Verknüpfung „Kostenstellen PlanIst“." : "") +
                          "\n\nDeine Daten liegen in der Datenbank\n" + SqliteStorage.DefaultPath +
                          "\nUm Daten von einem anderen Rechner zu übernehmen, kopiere diese Datei dort an dieselbe Stelle hier – bei geschlossener App.";
                if (quiet) return 0;
                Dialogs.Message(null, "Installation abgeschlossen", msg);
                if (d.StartAfter) Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });
                return 0;
            }
            catch (Exception ex)
            {
                if (!quiet) Dialogs.Message(null, "Installation fehlgeschlagen", ex.Message, DialogIcon.Error);
                return 2;
            }
        }

        public static int RunUninstall()
        {
            if (!Dialogs.Confirm(null, "Kostenstellen PlanIst deinstallieren?",
                "Programm, Verknüpfungen und der Eintrag unter „Apps & Features“ werden entfernt.\n\nDeine Daten in\n" + SqliteStorage.DefaultPath + "\nbleiben erhalten.",
                "Deinstallieren", true)) return 1;
            try
            {
                if (OtherInstanceRunning())
                {
                    Dialogs.Message(null, "Kostenstellen PlanIst läuft noch", "Bitte die App schließen und erneut deinstallieren.", DialogIcon.Warning);
                    return 1;
                }
                foreach (var l in new[] { DesktopLink, StartMenuLink }) if (File.Exists(l)) File.Delete(l);
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
                // Die laufende EXE kann sich nicht selbst löschen: nach kurzer Pause per cmd entfernen
                var cmd = $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{InstalledExe}\" & rmdir \"{InstallDir}\"";
                Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                Dialogs.Message(null, "Deinstallation abgeschlossen", "Kostenstellen PlanIst wurde entfernt. Deine Daten sind erhalten geblieben.");
                return 0;
            }
            catch (Exception ex)
            {
                Dialogs.Message(null, "Deinstallation fehlgeschlagen", ex.Message, DialogIcon.Error);
                return 2;
            }
        }

        private static bool OtherInstanceRunning()
        {
            int me = Environment.ProcessId;
            return Process.GetProcessesByName(AppName).Any(p => p.Id != me);
        }

        private static void CreateShortcut(string link, string target)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell nicht verfügbar.");
            dynamic shell = Activator.CreateInstance(t);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(link));
                dynamic sc = shell.CreateShortcut(link);
                sc.TargetPath = target;
                sc.WorkingDirectory = Path.GetDirectoryName(target);
                sc.IconLocation = target + ",0";
                sc.Description = "Kostenstellen Plan-Ist";
                sc.Save();
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc);
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }

        private static void RegisterUninstall()
        {
            using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
            var ver = typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            k.SetValue("DisplayName", "Kostenstellen Plan-Ist");
            k.SetValue("DisplayVersion", ver);
            k.SetValue("Publisher", "Kostenstellen PlanIst");
            k.SetValue("DisplayIcon", InstalledExe + ",0");
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            try { k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord); } catch { }
            k.SetValue("InstallDate", DateTime.Today.ToString("yyyyMMdd"));
        }
    }

    /// <summary>Dialog des Installationsprogramms.</summary>
    public sealed class InstallDialog : DialogBase
    {
        private readonly MacCheckBox desktop = new MacCheckBox { Text = "Verknüpfung auf dem Desktop" };
        private readonly MacCheckBox start = new MacCheckBox { Text = "Eintrag im Startmenü" };
        private readonly MacCheckBox run = new MacCheckBox { Text = "Nach der Installation starten" };
        public bool Desktop => desktop.Checked;
        public bool StartMenu => start.Checked;
        public bool StartAfter => run.Checked;

        public InstallDialog()
        {
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;
            Text = "Kostenstellen Plan-Ist installieren";
            TitleText = "Kostenstellen Plan-Ist installieren";
            bool update = File.Exists(Installer.InstalledExe);
            MessageText = (update ? "Die vorhandene Installation wird aktualisiert." : "Die App wird für dein Benutzerkonto installiert, Administratorrechte sind nicht nötig.") +
                          "\n\nZielordner:\n" + Installer.InstallDir;
            Icon2 = DialogIcon.App;
            DialogWidth = 500;
            desktop.SetCheckedSilently(true);
            start.SetCheckedSilently(true);
            run.SetCheckedSilently(true);
            AddFull(desktop, 24, 14);
            AddFull(start, 24, 4);
            AddFull(run, 24, 4);
            AddNote("Deine Daten liegen in der Datenbank „" + SqliteStorage.DefaultPath + "“. Vorhandene Daten aus „Dokumente\\Kostenstellen PlanIst“ werden beim ersten Start übernommen. Eine .NET-Installation ist nicht nötig.", 12);
            AddButton("Abbrechen", DialogResult.Cancel);
            AddButton(update ? "Aktualisieren" : "Installieren", DialogResult.OK, ButtonStyle.Primary);
        }
    }
}
