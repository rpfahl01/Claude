# Kostenstellen Plan-Ist – Website

Die Website bietet alle Funktionen der Desktop-App **Kostenstellen PlanIst** im Browser. Sie nutzt
Datenmodell, Datendatei, Import und Export der Desktop-App direkt (verlinkte Quelldateien aus
`../KostenstellenPlanIst/Model` und `../KostenstellenPlanIst/IO`). Berechnungen und Dateiformat sind
deshalb identisch, und die Datendatei der Desktop-App lässt sich unverändert verwenden.

* Server: ASP.NET Core (C#), läuft unter Windows, macOS und Linux, auch im Container
* Oberfläche: HTML, CSS und JavaScript ohne Build-Schritt und ohne Fremdbibliotheken, Grafiken als SVG
* keine Datenbank: Speicherung in der tabulatorgetrennten Datendatei, jede Änderung sofort

## Lokal starten

Voraussetzung: .NET SDK 10 oder neuer (das .NET 11 SDK der Desktop-App genügt).

**Windows:** Doppelklick auf `start-website.cmd`. Der Browser öffnet sich mit http://localhost:5080.
Beenden: Fenster schließen oder Strg+C.

Oder in der Eingabeaufforderung:

```
cd KostenstellenPlanIst.Web
dotnet run -c Release
```

Dann http://localhost:5080 im Browser öffnen. macOS/Linux: `./start-website.sh`.

### Welche Daten?

Ohne Angabe legt die Website beim ersten Start `daten\Kostenstellen PlanIst-daten.txt` an, gefüllt mit
den Beispieldaten aus `KostenstellenPlanIst\beispiel`. Zum Neubeginn mit den Beispieldaten den Ordner
`daten` löschen.

Eigene Datendatei (z. B. eine **Kopie** der Daten der Desktop-App):

```
start-website.cmd --daten "C:\Pfad\Kostenstellen PlanIst-daten.txt"
dotnet run -c Release -- --daten "C:\Pfad\Kostenstellen PlanIst-daten.txt"
```

Alternativ die Umgebungsvariable `PLANIST_DATEN` setzen. Gibt es die Datei noch nicht, startet die
Website leer und legt sie beim ersten Speichern an.

Desktop-App und Website nicht gleichzeitig auf **dieselbe** Datei schreiben lassen: Die Website liest
die Datei neu, wenn sie von außen geändert wurde, die Desktop-App aber nicht. Sie würde Änderungen der
Website beim nächsten eigenen Speichern überschreiben.

Andere Adresse oder anderer Port: `--urls http://localhost:6000` (oder `ASPNETCORE_URLS`).

## Funktionen

| Bereich | Funktion |
|---|---|
| Seitenleiste | Alle Kostenstellen, Gruppen (einklappbar, mit Anzahl), Kostenstellen, Ohne Gruppe; Breite ziehbar; „+“/„−“; Rechtsklick-Menü (Bearbeiten, Löschen, Gruppe zuordnen, Neue Kostenstelle/Gruppe, Gruppen verwalten); Doppelklick bearbeitet |
| Erfassung | Plan und Ist je Monat eingeben (direkt in den Zellen, Pfeiltasten, Enter/Tab, Entf, Bereich mit Umschalt oder Maus, Strg+C/Strg+V auch aus Excel); ΔPL, ΔPL %, Ist Vorjahr, Jahresspalte, Zusammenfassung mit FC; Jahresplan verteilen (gleichmäßig oder nach Vorjahres-Ist); Plan aus Vorjahres-Ist mit Veränderung in % |
| Auswertung (IBCS) | Monatsverlauf, Kostenstellenvergleich (auch nach Gruppen, mit Seiten), Größte Abweichungen; Auswahl, Jahr, „bis“-Monat, Einheit EUR/TEUR/Mio. EUR, Kosten (Farblogik), Kennzahlen-Kacheln |
| Kommentare | zu jedem Monat, zum Jahr bzw. zu jeder Zeile: Doppelklick, Enter, Rechtsklick oder „Kommentar…“; Marken mit der Maus verschieben; Entf löscht |
| Import | Plan- und Ist-Werte (Exportdatei) oder Ist-Werte aus .xlsx, .xlsm oder .csv mit Vorschau (Werte, addierte Zeilen, Fehler), unbekannte Kostenstellen optional anlegen, Importbericht als Textdatei |
| Export | alle Plan- und Ist-Werte, Kostenstellen und Kommentare als .xlsx |
| PNG | aktuelle Auswertung als Bild (doppelte Auflösung) |

Tastenkürzel: Strg+1/Strg+2 Erfassung/Auswertung, Strg+I Import, Strg+E Export, **Alt+N** neue
Kostenstelle (Strg+N belegt der Browser), Strg+G Gruppen verwalten, Strg+B Seitenleiste, Bild↑/Bild↓
Seiten. Die Übersicht steht auch hinter dem „?“ oben rechts.

Oberflächen-Einstellungen (Ansicht, Einheit, Seitenleiste …) speichert der Browser, nicht die Datendatei.

## Später veröffentlichen (Deployment)

Die Website ist eine normale ASP.NET-Core-Anwendung und lässt sich überall betreiben, wo .NET oder
Docker läuft (eigener Server, Azure App Service, ein Container-Dienst, ein NAS …).

```
dotnet publish KostenstellenPlanIst.Web -c Release -o publish
dotnet publish\KostenstellenPlanIst.Web.dll --urls http://0.0.0.0:8080 --daten "D:\Daten\Kostenstellen PlanIst-daten.txt"
```

Container (Vorlage, hier nicht getestet; im Wurzelordner des Repos bauen):

```
docker build -f KostenstellenPlanIst.Web/Dockerfile -t kostenstellen-planist .
docker run -p 8080:8080 -v planist-daten:/daten kostenstellen-planist
```

**Im Netz immer einen Zugangsschutz verwenden.** Eingebaut ist ein einfacher Schutz mit Benutzer und
Passwort (HTTP Basic, nur zusammen mit HTTPS sinnvoll): Umgebungsvariablen `PLANIST_BENUTZER` und
`PLANIST_PASSWORT` setzen. Für mehrere Benutzer oder Firmen-Anmeldung besser den Schutz des
Hosting-Dienstes oder eines vorgeschalteten Proxys nutzen.

Die Datendatei liegt auf dem Server; die Website ist für eine Person bzw. ein kleines Team gedacht
(gleichzeitige Änderungen gewinnen in der Reihenfolge ihres Eintreffens).

## Schnittstelle

| Methode | Pfad | Zweck |
|---|---|---|
| GET | `/api/data` | Gruppen, Kostenstellen, Werte, Kommentare |
| POST / PUT / DELETE | `/api/costcenters[/{nr}]` | Kostenstelle anlegen / ändern (auch Nummer, Gruppe) / löschen |
| POST / PUT / DELETE | `/api/groups[/{name}]`, POST `/api/groups/{name}/move` | Gruppen anlegen / umbenennen / löschen / verschieben |
| PUT | `/api/values` | Plan- und Ist-Werte als Sammeländerung |
| PUT | `/api/comments` | Kommentar setzen oder löschen (leerer Text), Marke verschieben |
| POST | `/api/import/preview`, `/api/import/apply` | Import mit Vorschau |
| GET | `/api/export` | .xlsx-Export |
