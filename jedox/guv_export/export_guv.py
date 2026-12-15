#!/usr/bin/env python3
"""GuV-Export aus Jedox (Dev) als CSV.

Liest den Cube GuV der Datenbank GuV_Planung über die Jedox OLAP HTTP API
und schreibt ihn als CSV (Semikolon, UTF-8):

* ohne Rule-Werte (use_rules=0)
* nur Basiselemente (base_only=1)
* leere Zellen werden ignoriert (skip_empty=1)

Das Ergebnis entspricht dem Integrator-Job ``job_GuV_Export`` (siehe
``etl/GuV_Export.xml``): eine Spalte je Dimension in Cube-Reihenfolge,
dazu die Spalte ``Wert``.

Zugangsdaten kommen nur aus Umgebungsvariablen:

    JEDOX_OLAP_URL   Basis-URL der OLAP API
                     (Standard: https://olap.dev-radeberger.cloud.jedox.com)
    JEDOX_USER       Benutzername
    JEDOX_PASSWORD   Passwort

Nur Python-Standardbibliothek, keine weiteren Pakete nötig.
"""

from __future__ import annotations

import argparse
import csv
import io
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

DEFAULT_URL = "https://olap.dev-radeberger.cloud.jedox.com"
VALUE_COLUMN = "Wert"
CELL_NUMERIC = 1
CELL_STRING = 2


class JedoxError(RuntimeError):
    pass


def parse_rows(text: str) -> list[list[str]]:
    """Jedox liefert CSV mit ';' als Trenner und '"' als Quote.

    Jede Zeile endet mit einem Trenner, daher fällt das letzte, leere Feld weg.
    """
    rows = []
    for row in csv.reader(io.StringIO(text), delimiter=";", quotechar='"'):
        if not row:
            continue
        if row[-1] == "":
            row = row[:-1]
        rows.append(row)
    return rows


class OlapClient:
    def __init__(self, base_url: str, timeout: float = 120.0):
        self.base_url = base_url.rstrip("/")
        self.timeout = timeout
        self.sid: str | None = None

    def _request(self, endpoint: str, params: dict, post: bool = False) -> list[list[str]]:
        params = dict(params)
        if self.sid and endpoint != "/server/login":
            params["sid"] = self.sid
        data = urllib.parse.urlencode(params)
        url = self.base_url + endpoint
        if post:
            req = urllib.request.Request(
                url,
                data=data.encode("utf-8"),
                headers={"Content-Type": "application/x-www-form-urlencoded"},
                method="POST",
            )
        else:
            req = urllib.request.Request(f"{url}?{data}", method="GET")
        try:
            with urllib.request.urlopen(req, timeout=self.timeout) as resp:
                body = resp.read().decode("utf-8")
        except urllib.error.HTTPError as exc:
            detail = exc.read().decode("utf-8", errors="replace").strip()
            raise JedoxError(f"{endpoint}: HTTP {exc.code} {detail}") from None
        return parse_rows(body)

    def login(self, user: str, password: str) -> None:
        rows = self._request(
            "/server/login", {"user": user, "extern_password": password}, post=True
        )
        if not rows or not rows[0]:
            raise JedoxError("Login lieferte keine Session-ID")
        self.sid = rows[0][0]

    def logout(self) -> None:
        if self.sid:
            try:
                self._request("/server/logout", {})
            finally:
                self.sid = None

    def cube_dimensions(self, database: str, cube: str) -> list[str]:
        """Dimensions-IDs des Cubes in Cube-Reihenfolge."""
        rows = self._request("/cube/info", {"name_database": database, "name_cube": cube})
        if not rows or len(rows[0]) < 4:
            raise JedoxError(f"Cube {database}/{cube} nicht gefunden")
        return rows[0][3].split(",")

    def dimension_names(self, database: str) -> dict[str, str]:
        rows = self._request("/database/dimensions", {"name_database": database})
        return {r[0]: r[1] for r in rows if len(r) >= 2}

    def element_names(self, database: str, dimension_id: str) -> dict[str, str]:
        rows = self._request(
            "/dimension/elements", {"name_database": database, "dimension": dimension_id}
        )
        return {r[0]: r[1] for r in rows if len(r) >= 2}

    def export_cells(self, database: str, cube: str, blocksize: int = 10000):
        """Liefert (type, value, [element-ids]) für alle Basiszellen ohne Rules."""
        path = None
        while True:
            params = {
                "name_database": database,
                "name_cube": cube,
                "blocksize": blocksize,
                "use_rules": 0,
                "base_only": 1,
                "skip_empty": 1,
                "type": 0,
            }
            if path:
                params["path"] = path
            rows = self._request("/cell/export", params)
            # Letzte Zeile: Fortschritt;Maximum
            progress = rows.pop() if rows and len(rows[-1]) == 2 else None
            cells = [r for r in rows if len(r) >= 4]
            for r in cells:
                cell_type = int(r[0])
                if cell_type not in (CELL_NUMERIC, CELL_STRING):
                    raise JedoxError(f"Fehlerhafte Zelle {r[3]}: {r[2]}")
                yield cell_type, r[2], r[3].split(",")
            if not cells:
                return
            if progress and progress[0] == progress[1]:
                return
            path = cells[-1][3]


def format_value(cell_type: int, raw: str) -> str:
    if cell_type == CELL_NUMERIC:
        return repr(float(raw))
    return raw


def export(client: OlapClient, database: str, cube: str, out, blocksize: int) -> int:
    dim_ids = client.cube_dimensions(database, cube)
    dim_names = client.dimension_names(database)
    elements = [client.element_names(database, d) for d in dim_ids]

    writer = csv.writer(out, delimiter=";", quoting=csv.QUOTE_MINIMAL, lineterminator="\n")
    writer.writerow([dim_names.get(d, d) for d in dim_ids] + [VALUE_COLUMN])
    count = 0
    for cell_type, value, path in client.export_cells(database, cube, blocksize):
        names = [elements[i].get(eid, eid) for i, eid in enumerate(path)]
        writer.writerow(names + [format_value(cell_type, value)])
        count += 1
    return count


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--database", default="GuV_Planung")
    parser.add_argument("--cube", default="GuV")
    parser.add_argument(
        "-o", "--output", default=None,
        help="Zieldatei (Standard: <Datenbank>_<Cube>_export.csv, '-' für stdout)",
    )
    parser.add_argument("--blocksize", type=int, default=10000)
    args = parser.parse_args(argv)

    user = os.environ.get("JEDOX_USER")
    password = os.environ.get("JEDOX_PASSWORD")
    if not user or not password:
        print("JEDOX_USER und JEDOX_PASSWORD müssen gesetzt sein.", file=sys.stderr)
        return 2
    base_url = os.environ.get("JEDOX_OLAP_URL", DEFAULT_URL)
    output = args.output or f"{args.database}_{args.cube}_export.csv"

    client = OlapClient(base_url)
    try:
        client.login(user, password)
        if output == "-":
            count = export(client, args.database, args.cube, sys.stdout, args.blocksize)
        else:
            tmp = output + ".tmp"
            with open(tmp, "w", encoding="utf-8", newline="") as fh:
                count = export(client, args.database, args.cube, fh, args.blocksize)
            os.replace(tmp, output)
    except (JedoxError, urllib.error.URLError) as exc:
        print(f"Export fehlgeschlagen: {exc}", file=sys.stderr)
        return 1
    finally:
        try:
            client.logout()
        except Exception:
            pass
    print(f"{count} Zellen exportiert nach {output}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
