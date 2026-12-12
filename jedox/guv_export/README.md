# GuV-Export aus Jedox Dev

Exportiert den Cube **GuV** der Datenbank **GuV_Planung** aus Jedox Dev
(`dev-radeberger.cloud.jedox.com`) als CSV.

| Einstellung   | Wert                                                        |
|---------------|-------------------------------------------------------------|
| Dimensionen   | Jahr, Monat, Version, Kostenstelle, Konto, Buchungskreis    |
| Rule-Werte    | nein, nur gespeicherte Werte                                |
| Elemente      | nur Basiselemente                                           |
| Leere Zellen  | werden ignoriert                                            |
| Format        | CSV, Trenner `;`, UTF-8, Kopfzeile, Wertspalte `Wert`       |

Zwei Wege führen zum selben Ergebnis:

1. **`export_guv.py`**: Python-Skript über die Jedox OLAP HTTP API, läuft
   außerhalb von Jedox (lokal, CI, Server).
2. **`etl/GuV_Export.xml`**: das Integrator-Projekt `GuV_Export` in Jedox Dev
   (Job `job_GuV_Export`, Scheduler-Aufgabe `Daily_GuV_Export` täglich 06:00).
   Es schreibt nach `//Administration/Administration/GuV_Export.csv` im
   Jedox-Dateispeicher.

## Skript

Benötigt Python 3.9 oder neuer, sonst nichts.

```bash
export JEDOX_USER=...          # Jedox-Benutzer mit Leserecht auf GuV_Planung
export JEDOX_PASSWORD=...      # nie ins Repo schreiben
# optional, Standard ist Dev:
export JEDOX_OLAP_URL=https://olap.dev-radeberger.cloud.jedox.com

python jedox/guv_export/export_guv.py                 # -> GuV_Planung_GuV_export.csv
python jedox/guv_export/export_guv.py -o guv.csv
python jedox/guv_export/export_guv.py -o -            # auf stdout
python jedox/guv_export/export_guv.py --database X --cube Y
```

Ablauf: Login über `/server/login`, Dimensionen und Elementnamen lesen, dann
`/cell/export` mit `use_rules=0`, `base_only=1`, `skip_empty=1` in Blöcken
(`--blocksize`, Standard 10000) bis alle Zellen gelesen sind, zum Schluss
Logout. Die Datei wird erst als `.tmp` geschrieben und danach umbenannt, ein
abgebrochener Lauf hinterlässt also keine halbe CSV.

Exit-Codes: `0` ok, `1` Fehler bei Jedox oder Netzwerk, `2` Zugangsdaten fehlen.

Hinweise:

- Die OLAP API von Jedox Cloud liegt unter `https://olap.<instanz>.cloud.jedox.com`.
  Der Benutzer braucht ein Jedox-Passwort. Reine SSO-Benutzer können sich
  dort nicht anmelden, dafür einen technischen Benutzer anlegen.
- Zahlen werden wie im Integrator-Export geschrieben (`1000.0`).

## Tests

Laufen gegen einen lokalen Fake-OLAP-Server, ohne Jedox-Zugang:

```bash
python -m unittest discover -s jedox/guv_export/tests -v
```

## ETL-Projekt

`etl/GuV_Export.xml` ist aus der Vorlage rekonstruiert, mit der das Projekt in
Dev angelegt wurde. Um sie mit dem echten Stand abzugleichen: in Jedox
Integrator das Projekt `GuV_Export` exportieren und die Datei hier ersetzen.
Import in eine andere Instanz: Integrator > Globale Projekte > Projekt importieren.
Der Zeitplan ist nicht Teil der XML und muss dort neu angelegt werden.
