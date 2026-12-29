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

# --- Aktualisieren, auch wenn alte und neue EXE schreibgeschützt sind (z. B. aus einer ZIP-Datei)
Set-ItemProperty -LiteralPath $exe -Name IsReadOnly -Value $true
Set-ItemProperty -LiteralPath $setup -Name IsReadOnly -Value $true
$p = Start-Process -FilePath $setup -ArgumentList '--install', '--quiet' -Wait -PassThru
Set-ItemProperty -LiteralPath $setup -Name IsReadOnly -Value $false
Pruefe 'Aktualisierung trotz Schreibschutz (Exit 0)' ($p.ExitCode -eq 0)
Pruefe 'Neue EXE nicht schreibgeschützt' (-not (Get-Item -LiteralPath $exe).IsReadOnly)

# --- Kommandozeile mit der installierten EXE
New-Item -ItemType Directory -Force -Path (Join-Path $root 'publish') | Out-Null
Copy-Item -LiteralPath $exe -Destination (Join-Path $root 'publish\Kostenstellen PlanIst.exe') -Force
& (Join-Path $PSScriptRoot 'test.ps1') -OhneBuild -Ausgabe (Join-Path $Ausgabe 'kommandozeile')
if ($LASTEXITCODE) { throw 'test.ps1 fehlgeschlagen' }

# --- SQLite-Datenbank am Standardort: Übernahme der früheren Textdatei, Import, fremde Datenbank
$alt = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Kostenstellen PlanIst'
New-Item -ItemType Directory -Force -Path $alt | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'beispiel\Kostenstellen PlanIst-daten.txt') -Destination $alt
$db = 'C:\Daten\Kostenstellen PlanIst.db'
Pruefe 'Datenbank noch nicht vorhanden' (-not (Test-Path -LiteralPath $db))
function App([string[]]$a) { (Start-Process -FilePath $exe -ArgumentList ($a | ForEach-Object { "`"$_`"" }) -Wait -PassThru).ExitCode }
function Abfrage([string]$sql) { python -c "import sqlite3,sys; print(sqlite3.connect(sys.argv[1]).execute(sys.argv[2]).fetchone()[0])" $db $sql }
Pruefe 'Export aus neuer Datenbank' ((App '--export', "$Ausgabe\export-db.xlsx") -eq 0)
Pruefe 'Datenbank angelegt' (Test-Path -LiteralPath $db)
Pruefe '12 Kostenstellen übernommen' ((Abfrage 'SELECT count(*) FROM kostenstellen') -eq '12')
Pruefe '288 Werte übernommen' ((Abfrage 'SELECT count(*) FROM werte') -eq '288')
# Exportdatei wieder einlesen: geänderte und fehlende Werte einer Kopie werden wiederhergestellt
$kopieDb = Join-Path $Ausgabe 'kopie.db'
Copy-Item -LiteralPath $db -Destination $kopieDb
python -c "import sqlite3,sys; c=sqlite3.connect(sys.argv[1]); c.execute('update werte set ist=null where kostenstelle=3200 and jahr=2026 and monat=3'); c.execute('update werte set plan=1 where kostenstelle=2000 and jahr=2026'); c.commit()" $kopieDb
Pruefe 'Import einer Exportdatei' ((App $kopieDb, '--import', "$Ausgabe\export-db.xlsx") -eq 0)
$gleich = python -c "import sqlite3,sys; r=[sqlite3.connect(p).execute('select * from werte order by 1,2,3').fetchall() for p in sys.argv[1:]]; print(r[0]==r[1])" $db $kopieDb
Pruefe 'Plan und Ist aus Exportdatei übernommen' ($gleich -eq 'True')
$vorher = Abfrage 'SELECT total(ist) FROM werte'
Pruefe 'Import in die Datenbank' ((App '--import', (Join-Path $root 'beispiel\ist-beispiel.xlsx')) -in 0, 4)
Pruefe 'Import gespeichert' ((Abfrage 'SELECT total(ist) FROM werte') -ne $vorher)
Pruefe 'Datenbank unbeschädigt' ((Abfrage 'PRAGMA integrity_check') -eq 'ok')
$fremd = Join-Path $Ausgabe 'fremd.db'
python -c "import sqlite3,sys; c=sqlite3.connect(sys.argv[1]); c.execute('create table x(a)'); c.commit()" $fremd
$hash = (Get-FileHash -LiteralPath $fremd).Hash
Pruefe 'Fremde Datenbank abgelehnt' ((App $fremd, '--import', (Join-Path $root 'beispiel\ist-beispiel.xlsx')) -notin 0, 4)
Pruefe 'Fremde Datenbank unverändert' ((Get-FileHash -LiteralPath $fremd).Hash -eq $hash)

# --- Oberfläche
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force | Out-Null } catch { Write-Host 'Auflösung bleibt unverändert' }
Start-Sleep 2

function Foto([string]$name, [string]$modus, [string]$auswahl, [string]$fenster, [switch]$Leer, [switch]$Standard) {
    $dir = Join-Path $Ausgabe "daten-$name"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $daten = Join-Path $dir 'Kostenstellen PlanIst-daten.txt'
    if (-not $Leer) { Copy-Item -LiteralPath (Join-Path $root 'beispiel\Kostenstellen PlanIst-daten.txt') -Destination $daten }
    Set-Content -LiteralPath (Join-Path $dir 'planist-einstellungen.txt') -Encoding utf8NoBOM -Value "modus=$modus", "auswahl=$auswahl", 'jahr=2026', "fenster=$fenster"
    $app = if ($Standard) { Start-Process -FilePath $exe -PassThru } else { Start-Process -FilePath $exe -ArgumentList "`"$daten`"" -PassThru }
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
Foto 'datenbank' '0' '*' '' -Standard
Write-Host 'Setup-Test bestanden.'
