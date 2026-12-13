# Baut Kostenstellen PlanIst und testet die Kommandozeile mit einer KOPIE der Daten:
#   --png für alle drei Ansichten, --export und --import.
# Die echte Datendatei in Dokumente\Kostenstellen PlanIst wird nie verändert.
#
# Aufruf (im Ordner KostenstellenPlanIst):
#   powershell -ExecutionPolicy Bypass -File tools\test.ps1
#   powershell -ExecutionPolicy Bypass -File tools\test.ps1 -Daten "C:\Pfad\zur\Kopie.txt" -OhneBuild

param(
    [string]$Daten = (Join-Path $PSScriptRoot '..\beispiel\Kostenstellen PlanIst-daten.txt'),
    [string]$Ausgabe = (Join-Path $env:TEMP 'PlanIst-Test'),
    [switch]$OhneBuild
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$exe = Join-Path $root 'publish\Kostenstellen PlanIst.exe'

if (-not $OhneBuild) {
    Push-Location $root
    try {
        dotnet publish -c Release
        if ($LASTEXITCODE -ne 0) { throw "Build fehlgeschlagen" }
    } finally { Pop-Location }
}
if (-not (Test-Path $exe)) { throw "Nicht gefunden: $exe" }

$echt = [IO.Path]::GetFullPath((Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Kostenstellen PlanIst\Kostenstellen PlanIst-daten.txt'))
if ([IO.Path]::GetFullPath($Daten) -eq $echt) {
    Write-Host "Hinweis: Es wird eine Kopie der echten Datendatei verwendet; das Original bleibt unverändert."
}

New-Item -ItemType Directory -Force -Path $Ausgabe | Out-Null
$kopie = Join-Path $Ausgabe 'Kostenstellen PlanIst-daten.txt'
Copy-Item -LiteralPath $Daten -Destination $kopie -Force

$fehler = 0
function Lauf([string]$name, [string[]]$argumente, [string]$datei) {
    if ($datei -and (Test-Path -LiteralPath $datei)) { Remove-Item -LiteralPath $datei -Force }
    $quoted = @("`"$kopie`"") + ($argumente | ForEach-Object { if ($_ -match '\s') { "`"$_`"" } else { $_ } })
    $p = Start-Process -FilePath $exe -ArgumentList $quoted -Wait -PassThru -NoNewWindow
    $ok = ($p.ExitCode -eq 0 -or $p.ExitCode -eq 4) -and (-not $datei -or (Test-Path -LiteralPath $datei))
    $groesse = if ($datei -and (Test-Path -LiteralPath $datei)) { '{0:N0} Bytes' -f (Get-Item -LiteralPath $datei).Length } else { '' }
    Write-Host ("{0,-34} Exit {1}  {2}  {3}" -f $name, $p.ExitCode, ($(if ($ok) { 'OK ' } else { 'FEHLER' })), $groesse)
    if (-not $ok) { $script:fehler++ }
}

$jahr = (Get-Date).Year
Lauf 'PNG Monatsverlauf (alle)'        @('--png', "$Ausgabe\ansicht0-alle.png", '--view', '0', '--year', "$jahr") "$Ausgabe\ansicht0-alle.png"
Lauf 'PNG Monatsverlauf (KST 2000)'    @('--png', "$Ausgabe\ansicht0-kst2000.png", '--view', '0', '--year', "$jahr", '--kst', '2000') "$Ausgabe\ansicht0-kst2000.png"
Lauf 'PNG Kostenstellenvergleich'      @('--png', "$Ausgabe\ansicht1-alle.png", '--view', '1', '--year', "$jahr") "$Ausgabe\ansicht1-alle.png"
Lauf 'PNG Vergleich nach Gruppen'      @('--png', "$Ausgabe\ansicht1-gruppen.png", '--view', '1', '--year', "$jahr", '--gruppen') "$Ausgabe\ansicht1-gruppen.png"
Lauf 'PNG Vergleich Seite 2'           @('--png', "$Ausgabe\ansicht1-seite2.png", '--view', '1', '--year', "$jahr", '--page', '2', '--height', '520') "$Ausgabe\ansicht1-seite2.png"
Lauf 'PNG Größte Abweichungen'         @('--png', "$Ausgabe\ansicht2-alle.png", '--view', '2', '--year', "$jahr") "$Ausgabe\ansicht2-alle.png"
Lauf 'PNG klein (wenig Höhe)'          @('--png', "$Ausgabe\ansicht0-klein.png", '--view', '0', '--year', "$jahr", '--width', '900', '--height', '480', '--scale', '1') "$Ausgabe\ansicht0-klein.png"
Lauf 'Export .xlsx'                    @('--export', "$Ausgabe\export.xlsx") "$Ausgabe\export.xlsx"
$bsp = Join-Path $root 'beispiel\ist-beispiel.xlsx'
if (Test-Path -LiteralPath $bsp) {
    Lauf 'Import .xlsx (Kopie)'        @('--import', $bsp, '--report', "$Ausgabe\import-bericht.txt") "$Ausgabe\import-bericht.txt"
}

Write-Host ""
Write-Host "Ergebnisse: $Ausgabe"
if ($fehler -gt 0) { Write-Host "$fehler Test(s) fehlgeschlagen."; exit 1 }
Write-Host "Alle Tests bestanden."
