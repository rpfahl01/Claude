# Prüft das fertige Installationsprogramm (setup\Kostenstellen PlanIst Setup.exe) unter Windows:
# still installieren, Dateien/Verknüpfungen/Registrierung, Kommandozeile (test.ps1) mit der installierten EXE,
# dann die Oberfläche mit einer Kopie der Beispieldaten starten und fotografieren.
# Gedacht für den Testrechner von GitHub Actions: installiert die App im angemeldeten Benutzerkonto.

param([string]$Ausgabe = (Join-Path $env:TEMP 'PlanIst-Setup-Test'))

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
New-Item -ItemType Directory -Force -Path $Ausgabe | Out-Null
$Ausgabe = (Resolve-Path $Ausgabe).Path

function Pruefe([string]$name, [bool]$ok) {
    Write-Host ("{0,-46} {1}" -f $name, $(if ($ok) { 'OK' } else { 'FEHLER' }))
    if (-not $ok) { throw "Fehlgeschlagen: $name" }
}

# --- Installation
$setup = Join-Path $root 'setup\Kostenstellen PlanIst Setup.exe'
$p = Start-Process -FilePath $setup -ArgumentList '--install', '--quiet' -Wait -PassThru
Pruefe 'Installation (Exit 0)' ($p.ExitCode -eq 0)
$exe = Join-Path $env:LOCALAPPDATA 'Programs\Kostenstellen PlanIst\Kostenstellen PlanIst.exe'
Pruefe 'Programmdatei' (Test-Path -LiteralPath $exe)
Pruefe 'Verknüpfung Desktop' (Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Kostenstellen PlanIst.lnk'))
Pruefe 'Verknüpfung Startmenü' (Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('Programs')) 'Kostenstellen PlanIst.lnk'))
Pruefe 'Eintrag Apps & Features' (Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\KostenstellenPlanIst')

# --- Kommandozeile mit der installierten EXE
New-Item -ItemType Directory -Force -Path (Join-Path $root 'publish') | Out-Null
Copy-Item -LiteralPath $exe -Destination (Join-Path $root 'publish\Kostenstellen PlanIst.exe') -Force
& (Join-Path $PSScriptRoot 'test.ps1') -OhneBuild -Ausgabe (Join-Path $Ausgabe 'kommandozeile')
if ($LASTEXITCODE) { throw 'test.ps1 fehlgeschlagen' }

# --- Oberfläche
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { Write-Host 'Auflösung bleibt unverändert' }
Start-Sleep 2

function Foto([string]$name, [string]$modus, [string]$auswahl, [string]$fenster, [switch]$Leer) {
    $dir = Join-Path $Ausgabe "daten-$name"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $daten = Join-Path $dir 'Kostenstellen PlanIst-daten.txt'
    if (-not $Leer) { Copy-Item -LiteralPath (Join-Path $root 'beispiel\Kostenstellen PlanIst-daten.txt') -Destination $daten }
    Set-Content -LiteralPath (Join-Path $dir 'planist-einstellungen.txt') -Encoding utf8NoBOM -Value "modus=$modus", "auswahl=$auswahl", 'jahr=2026', "fenster=$fenster"
    $app = Start-Process -FilePath $exe -ArgumentList "`"$daten`"" -PassThru
    Start-Sleep 7
    $app.Refresh()
    Pruefe "Fenster offen: $name" ((-not $app.HasExited) -and $app.MainWindowHandle -ne 0 -and $app.MainWindowTitle -like 'Kostenstellen Plan-Ist*')
    $s = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = [System.Drawing.Bitmap]::new($s.Width, $s.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($s.Location, [System.Drawing.Point]::Empty, $s.Size)
    $bmp.Save((Join-Path $Ausgabe "$name.png")); $g.Dispose(); $bmp.Dispose()
    $app.CloseMainWindow() | Out-Null
    Pruefe "Fenster schließt: $name" ($app.WaitForExit(10000))
}

Foto 'erfassung' '0' 'K:2000' '20;20;1440;900;0'
Foto 'erfassung-klein' '0' 'K:2000' '20;20;960;620;0'
Foto 'auswertung' '1' '*' '20;20;1440;900;0'
Foto 'neu-leer' '0' '*' '20;20;1200;800;0' -Leer
Write-Host 'Setup-Test bestanden.'
