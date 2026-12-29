# Kostenstellen Plan-Ist

Windows-Desktop-App für die Plan/Ist-Kontrolle von Kostenstellen mit Auswertungen nach den
International Business Communication Standards (IBCS). Oberfläche auf Deutsch.

* C# / .NET 11, WinForms (`net11.0-windows`), ohne Visual-Studio-Designer einziges NuGet-Paket: `Microsoft.Data.Sqlite`
* eigene Steuerelemente im schlichten macOS-Stil (Titelleiste, Segmentumschalter, Buttons, Popups,
  Checkbox, Seitenleiste, Dialoge) – keine `MessageBox`
* High-DPI (PerMonitorV2), eigenes App-Symbol (`app.ico`)

## Website

Dieselben Funktionen gibt es auch im Browser: siehe `../KostenstellenPlanIst.Web/README.md`
(lokal starten mit `start-website.cmd`).

## Bauen

Voraussetzung: .NET 11 SDK. Zum Starten der EXE genügt die .NET 11 Desktop Runtime.

```
cd KostenstellenPlanIst
dotnet publish -c Release
```

Ergebnis: `publish\Kostenstellen PlanIst.exe` (eine Datei, win-x64, nicht self-contained).

## Installationsprogramm

```
dotnet publish -c Release -p:Setup=true
```

Ergebnis: `setup\Kostenstellen PlanIst Setup.exe` (self-contained, ca. 50 MB). Auf dem Zielrechner ist
**kein .NET nötig** und keine Administratorrechte. Die Setup-EXE installiert die App nach
`%LOCALAPPDATA%\Programs\Kostenstellen PlanIst`, legt Verknüpfungen auf dem Desktop und im Startmenü
an und trägt sie unter „Apps & Features“ ein (Deinstallieren dort oder mit `--uninstall`).
Erneutes Ausführen aktualisiert eine vorhandene Installation. Ohne Rückfragen: `"Kostenstellen PlanIst Setup.exe" --install --quiet` (Desktop- und Startmenü-Verknüpfung, Exit 0 = OK, 3 = App läuft noch).

Daten übertragen: Auf dem alten Rechner die Datei `C:\Daten\Kostenstellen PlanIst.db` kopieren und auf
dem neuen Rechner an dieselbe Stelle legen (App dabei geschlossen). Die Daten bleiben bei Installation
und Deinstallation unberührt.

GitHub baut und prüft das Installationsprogramm bei jeder Änderung automatisch unter Windows (Workflow
„Desktop-App bauen“, Artefakt `Kostenstellen-PlanIst-Setup`). Die EXE ist nicht signiert, deshalb kann
Windows SmartScreen beim ersten Start warnen („Weitere Informationen“ → „Trotzdem ausführen“).

## Testen

```
powershell -ExecutionPolicy Bypass -File tools\test.ps1
```

Das Skript baut die App und prüft mit einer **Kopie** der Beispieldaten (`beispiel\`) alle drei
Ansichten per `--png`, den Export per `--export` und den Import per `--import`. Die Bilder und der
Bericht liegen danach in `%TEMP%\PlanIst-Test`. Die echte Datendatei wird nie verändert.
`tools\test-setup.ps1` prüft zusätzlich Installation und SQLite-Datenbank; es ist für den GitHub-Testrechner gedacht.
Mit `-Daten "<Pfad>"` lässt sich eine Kopie der eigenen Daten prüfen.

Läuft PlanIst bereits, die Datendatei nicht von außen ändern: Die App schreibt bei jeder Änderung
ihren Stand und würde fremde Änderungen überschreiben.

## Daten

Die Desktop-App speichert in einer lokalen **SQLite-Datenbank**: `C:\Daten\Kostenstellen PlanIst.db`.
SQLite steckt in der App, es muss nichts installiert werden. Jede Änderung wird sofort und als Transaktion
gespeichert. Fehlt die Datenbank, legt die App sie beim Start an und übernimmt dabei die Textdatei der
Vorversion (siehe unten); die Textdatei bleibt unverändert und wird danach nicht mehr benutzt.
Eine fremde Datenbank gleichen Namens wird nicht überschrieben, sondern mit einer Meldung abgelehnt.

| Tabelle / Sicht | Inhalt |
|---|---|
| `gruppen` | Gruppen mit Reihenfolge |
| `kostenstellen` | Nummer, Name, Gruppe |
| `werte` | Plan und Ist in EUR je Kostenstelle, Jahr, Monat |
| `kommentare` | Kommentare der Auswertung (Objekt wie unten) |
| `sonstige_zeilen` | nicht lesbare Zeilen aus der früheren Textdatei |
| `plan_ist` (Sicht) | Werte mit Name, Gruppe und Abweichung, für eigene Abfragen |

Andere Programme (z. B. DB Browser for SQLite) sollten nur lesen, solange die App läuft: Sie schreibt bei
jeder Änderung ihren Stand. Als erstes Argument lässt sich eine andere Datenbank (`.db`, `.sqlite`) oder eine
Textdatei (`.txt`) übergeben.

### Textdatei (Website und frühere Versionen)

`Dokumente\Kostenstellen PlanIst\Kostenstellen PlanIst-daten.txt` (UTF-8, tabulatorgetrennt),
alternativ als erstes Argument übergeben. Jede Änderung wird sofort gespeichert.

| Zeile | Aufbau |
|---|---|
| Gruppe | `GRP<TAB>Gruppe` |
| Kostenstelle | `KST<TAB>Nr<TAB>Name<TAB>Gruppe` (Gruppe darf leer sein) |
| Wert | `VAL<TAB>Nr<TAB>Jahr<TAB>Monat<TAB>Plan<TAB>Ist` (Plan/Ist dürfen leer sein, Zahlen invariant) |
| Kommentar | `CMT<TAB>Objekt<TAB>Jahr<TAB>Monat<TAB>Kommentar[<TAB>dx<TAB>dy]` |

Objekt: `*` (alle), `G:Gruppe`, `U` (ohne Gruppe) oder `K:Nr`. Monat 0 = kumulierter Vergleich
(im Monatsverlauf die Jahresspalte). `dx`/`dy` ist der Versatz der Kommentarmarke in Pixeln.
Zeilenumbrüche im Kommentar werden als `\n` gespeichert.

Oberflächen-Einstellungen (Seitenleiste, Ansicht, Einheit, Fenster …) stehen in
`planist-einstellungen.txt` neben der Datenbank bzw. Datendatei.

## Bedienung

| Taste | Funktion |
|---|---|
| Strg+1 / Strg+2 | Erfassung / Auswertung |
| Strg+I / Strg+E | Importieren… / Exportieren… |
| Strg+N | Neue Kostenstelle |
| Strg+G | Gruppen verwalten |
| Strg+B | Seitenleiste ein-/ausblenden |
| Entf | Zellen bzw. Kommentar löschen |
| Enter | Kommentar bearbeiten (Auswertung) |
| Bild↑ / Bild↓ | Seite wechseln (Kostenstellenvergleich) |

## Kommandozeile

```
"Kostenstellen PlanIst.exe" [datendatei] --import ist.xlsx [--report bericht.txt] [--create]
"Kostenstellen PlanIst.exe" [datendatei] --export ausgabe.xlsx
"Kostenstellen PlanIst.exe" [datendatei] --png bild.png --view 0|1|2 [--year 2026] [--kst n] [--page n]
```

Weitere Optionen für `--png`: `--bis 1..12`, `--unit EUR|TEUR|Mio`, `--keine-kosten`,
`--keine-kennzahlen`, `--gruppen`, `--width`, `--height` (logische Pixel, Standard 1400×900) und
`--scale` (Standard 1,5). `--kst` nimmt eine Kostenstellennummer oder `G:Gruppe`, `U`, `*`.
`--create` legt beim Import unbekannte Kostenstellen an.

Exit-Codes: 0 OK, 1 falsche Argumente, 2 Fehler, 3 Speichern fehlgeschlagen, 4 Import mit fehlerhaften Zeilen.

Import, zwei Formen:

* **Exportform** (Plan und Ist): Kopfzeile mit `Kostenstelle`, `Jahr`, `Monat` und `Plan` und/oder `Ist`, Reihenfolge
  beliebig, weitere Spalten werden ignoriert. Eine exportierte Datei lässt sich so bearbeiten und wieder einlesen.
  Leere Zellen ändern nichts; `Name` und `Gruppe` gelten nur für neu angelegte Kostenstellen.
* **Ist-Liste**: Spalten A Kostenstelle, B Monat (Zahl, Name oder Datum), C Jahr, D Wert; eine Kopfzeile wird erkannt.

Gelesen wird das erste Tabellenblatt. Doppelte Kombinationen werden addiert, vorhandene Werte derselben Monate ersetzt.
