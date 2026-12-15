"""Tests gegen einen lokalen Fake-OLAP-Server (kein Jedox-Zugang nötig).

Aufruf: python -m unittest discover -s jedox/guv_export/tests
"""

import csv
import io
import os
import sys
import threading
import unittest
import urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import export_guv  # noqa: E402

DIMS = ["Jahr", "Monat", "Version", "Kostenstelle", "Konto", "Buchungskreis"]
ELEMENTS = {
    "Jahr": ["2025", "2026"],
    "Monat": ["Jan", "Feb", "Mär"],
    "Version": ["Plan", "Ist"],
    "Kostenstelle": ["Produktion", "Vertrieb"],
    "Konto": ["Materialaufwand", "Umsatz; Inland"],
    "Buchungskreis": ["0100"],
}
# Basiszellen (Element-Namen -> Wert), in Export-Reihenfolge
CELLS = [
    (("2025", "Jan", "Plan", "Produktion", "Materialaufwand", "0100"), "1000"),
    (("2025", "Feb", "Plan", "Produktion", "Materialaufwand", "0100"), "1200.5"),
    (("2025", "Mär", "Plan", "Vertrieb", "Umsatz; Inland", "0100"), "-950"),
    (("2026", "Jan", "Ist", "Vertrieb", "Umsatz; Inland", "0100"), "3"),
    (("2026", "Feb", "Ist", "Produktion", "Materialaufwand", "0100"), "42"),
]


def eid(dim, name):
    return str(ELEMENTS[dim].index(name))


def path_of(names):
    return ",".join(eid(d, n) for d, n in zip(DIMS, names))


def q(s):
    return '"' + s.replace('"', '""') + '"'


class FakeOlap(BaseHTTPRequestHandler):
    requests = []

    def log_message(self, *args):
        pass

    def _reply(self, body, status=200):
        data = body.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_POST(self):
        length = int(self.headers["Content-Length"])
        params = urllib.parse.parse_qs(self.rfile.read(length).decode())
        if self.path == "/server/login" and params == {"user": ["u"], "extern_password": ["p"]}:
            return self._reply('"SID1";3600;"";0;\n')
        self._reply("1018;authentication failed;\n", 400)

    def do_GET(self):
        url = urllib.parse.urlparse(self.path)
        p = {k: v[0] for k, v in urllib.parse.parse_qs(url.query).items()}
        FakeOlap.requests.append((url.path, p))
        if p.get("sid") != "SID1":
            return self._reply("1015;invalid session;\n", 400)
        if url.path == "/server/logout":
            return self._reply("1;\n")
        if url.path == "/cube/info":
            return self._reply(f'7;"GuV";6;{",".join(map(str, range(6)))};0;0;1;0;1;\n')
        if url.path == "/database/dimensions":
            return self._reply("".join(f'{i};{q(d)};0;0;0;0;0;;;;1;\n' for i, d in enumerate(DIMS)))
        if url.path == "/dimension/elements":
            dim = DIMS[int(p["dimension"])]
            return self._reply("".join(f'{i};{q(n)};{i};0;0;0;1;0;;0;;;\n'
                                       for i, n in enumerate(ELEMENTS[dim])))
        if url.path == "/cell/export":
            assert (p["use_rules"], p["base_only"], p["skip_empty"]) == ("0", "1", "1")
            size = int(p["blocksize"])
            paths = [path_of(n) for n, _ in CELLS]
            start = paths.index(p["path"]) + 1 if "path" in p else 0
            block = CELLS[start:start + size]
            body = "".join(f'1;1;{v};{path_of(n)};\n' for n, v in block)
            body += f"{start + len(block)};{len(CELLS)};\n"
            return self._reply(body)
        self._reply("404;not found;\n", 404)


class ExportTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = ThreadingHTTPServer(("127.0.0.1", 0), FakeOlap)
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()
        cls.url = f"http://127.0.0.1:{cls.server.server_address[1]}"

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()

    def run_export(self, blocksize):
        FakeOlap.requests = []
        client = export_guv.OlapClient(self.url)
        client.login("u", "p")
        out = io.StringIO()
        n = export_guv.export(client, "GuV_Planung", "GuV", out, blocksize)
        client.logout()
        return n, out.getvalue()

    def test_export_matches_expected_csv(self):
        for blocksize in (1, 2, 10000):
            with self.subTest(blocksize=blocksize):
                n, text = self.run_export(blocksize)
                self.assertEqual(n, len(CELLS))
                rows = list(csv.reader(io.StringIO(text), delimiter=";"))
                self.assertEqual(rows[0], DIMS + ["Wert"])
                expected = [list(names) + [repr(float(v))] for names, v in CELLS]
                self.assertEqual(rows[1:], expected)

    def test_paging_uses_last_path(self):
        self.run_export(2)
        exports = [p for path, p in FakeOlap.requests if path == "/cell/export"]
        self.assertEqual(len(exports), 3)
        self.assertNotIn("path", exports[0])
        self.assertEqual(exports[1]["path"], path_of(CELLS[1][0]))

    def test_field_with_semicolon_is_quoted(self):
        _, text = self.run_export(10000)
        self.assertIn('"Umsatz; Inland"', text)

    def test_wrong_password(self):
        client = export_guv.OlapClient(self.url)
        with self.assertRaises(export_guv.JedoxError):
            client.login("u", "falsch")

    def test_main_requires_env(self):
        env = {k: os.environ.pop(k) for k in ("JEDOX_USER", "JEDOX_PASSWORD") if k in os.environ}
        try:
            self.assertEqual(export_guv.main(["-o", "-"]), 2)
        finally:
            os.environ.update(env)

    def test_main_writes_file(self):
        import tempfile
        with tempfile.TemporaryDirectory() as tmp:
            target = os.path.join(tmp, "out.csv")
            os.environ.update(JEDOX_USER="u", JEDOX_PASSWORD="p", JEDOX_OLAP_URL=self.url)
            try:
                self.assertEqual(export_guv.main(["-o", target]), 0)
            finally:
                for k in ("JEDOX_USER", "JEDOX_PASSWORD", "JEDOX_OLAP_URL"):
                    os.environ.pop(k)
            with open(target, encoding="utf-8") as fh:
                self.assertTrue(fh.readline().startswith("Jahr;Monat;"))
            self.assertFalse(os.path.exists(target + ".tmp"))


if __name__ == "__main__":
    unittest.main()
