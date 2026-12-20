from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import threading
import unittest
from urllib.parse import urlsplit, parse_qs
from uuid import uuid4

from axonforge_client import AxonForgeClient, AxonForgeError


class Handler(BaseHTTPRequestHandler):
    calls = []
    def log_message(self, *_): pass
    def do_GET(self):
        Handler.calls.append((self.path, self.headers.get("Authorization")))
        if self.path.endswith("/redirect"):
            self.send_response(302)
            self.send_header("Location", "http://127.0.0.1:1/secret")
            self.end_headers()
            return
        if self.path.endswith("/fail"):
            self.send_response(401)
            self.end_headers()
            self.wfile.write(b"private credential response")
            return
        data = json.dumps({"route": self.path}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


class ClientTests(unittest.TestCase):
    def setUp(self):
        Handler.calls.clear()
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.url = f"http://127.0.0.1:{self.server.server_port}"
        self.client = AxonForgeClient(self.url, "fixture-token", allow_loopback_fixture=True)

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join()

    def test_assets_and_trend_use_actual_read_routes_and_encoded_queries(self):
        self.client.assets(search="Pump & motor", sort_by="locationId", page_size=50)
        path, auth = Handler.calls[-1]
        self.assertEqual(urlsplit(path).path, "/api/v1/assets")
        self.assertEqual(parse_qs(urlsplit(path).query)["search"], ["Pump & motor"])
        self.assertEqual(auth, "Bearer fixture-token")
        now = datetime.now(timezone.utc)
        self.client.trend(uuid4(), now-timedelta(hours=1), now, bucket_minutes=5)
        self.assertEqual(urlsplit(Handler.calls[-1][0]).path, "/api/v1/observations/trend")
        self.assertEqual(parse_qs(urlsplit(Handler.calls[-1][0]).query)["bucketMinutes"], ["5"])
        with self.assertRaises(ValueError): self.client.trend(uuid4(), now, now)
        with self.assertRaises(ValueError): self.client.asset("../identity/users")

    def test_core_platform_is_asset_read_only(self):
        core = AxonForgeClient(self.url, "sk_fixture-key", core_platform=True, allow_loopback_fixture=True)
        core.asset(uuid4())
        self.assertEqual(Handler.calls[-1][1], "CorePlatform sk_fixture-key")
        n = len(Handler.calls)
        with self.assertRaises(AxonForgeError): core.asset_handoff(uuid4())
        with self.assertRaises(AxonForgeError): core.simvora_capabilities()
        self.assertEqual(n, len(Handler.calls))

    def test_no_redirect_or_secret_response_leak(self):
        with self.assertRaises(AxonForgeError) as exc: self.client._get("redirect")
        self.assertEqual(exc.exception.status, 302)
        self.assertEqual(len(Handler.calls), 1)
        with self.assertRaises(AxonForgeError) as exc: self.client._get("fail")
        self.assertEqual(exc.exception.status, 401)
        self.assertNotIn("private", str(exc.exception))
        with self.assertRaises(ValueError): AxonForgeClient(self.url, "invalid")
        with self.assertRaises(ValueError): AxonForgeClient("https://example.com/path", "token")


if __name__ == "__main__":
    unittest.main()
