"""Detect drift between the device-only public proxy and the API contract."""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[2]


class IngressContractTests(unittest.TestCase):
    def test_edge_proxy_covers_exact_device_routes_without_admin_routes(self):
        endpoints = (ROOT / "src/Robotics.Api/Edge/EdgeEndpoints.cs").read_text()
        paths = {"/api/v1/edge" + path for path in re.findall(
            r'device\.Map(?:Get|Post)\("([^"]+)"', endpoints)}
        self.assertIn("/api/v1/edge/configuration/acknowledgement", paths)
        caddy = (ROOT / "deploy/Caddyfile.example").read_text()
        allowed = re.search(r"^\s*@edge path (.+)$", caddy, re.MULTILINE)
        self.assertIsNotNone(allowed)
        self.assertEqual(paths, set(allowed.group(1).split()))
        self.assertIn("respond 404", caddy)


class IngressReadinessTests(unittest.TestCase):
    def setUp(self):
        import sys
        sys.path.insert(0, str(ROOT / "deploy"))
        self.addCleanup(sys.path.remove, str(ROOT / "deploy"))
        import check_release
        self.release = check_release

    def test_tls_readiness_requires_trusted_https_and_rejects_redirects(self):
        from unittest.mock import patch
        headers = {"strict-transport-security": "max-age=31536000",
                   "content-security-policy": "script-src 'nonce-abc123'"}
        with patch.object(self.release, "get_https", return_value=(200, headers, 40)) as get:
            receipt = self.release.check_ingress("https://app.example.invalid", "web", 30)
            self.assertEqual({"certificateDaysRemaining": 40, "status": "verified"}, receipt)
            get.assert_called_once_with("app.example.invalid", 443, "/login")
        for origin in ("http://app.example.invalid", "https://user@app.example.invalid",
                       "https://app.example.invalid/admin", "https://app.example.invalid?secret=x"):
            with self.assertRaises(ValueError):
                self.release.check_ingress(origin, "web", 30)
        for response in ((302, headers, 40), (200, headers, 29), (200, {}, 40)):
            with patch.object(self.release, "get_https", return_value=response):
                with self.assertRaises(ValueError):
                    self.release.check_ingress("https://app.example.invalid", "web", 30)

    def test_edge_ingress_requires_acknowledgement_boundary_and_admin_denial(self):
        from unittest.mock import patch
        headers = {"strict-transport-security": "max-age=31536000"}
        for code in (401, 503):
            with patch.object(self.release, "get_https", side_effect=[(code, headers, 40),
                    (404, headers, 40)]) as get:
                receipt = self.release.check_ingress("https://edge.example.invalid", "edge", 30)
                self.assertEqual(code, receipt["anonymousAcknowledgementStatus"])
                self.assertEqual("/api/v1/edge/configuration/acknowledgement", get.call_args_list[0].args[2])
                self.assertEqual("POST", get.call_args_list[0].kwargs["method"])
                self.assertEqual("/api/v1/identity/me", get.call_args_list[1].args[2])
        with patch.object(self.release, "get_https", side_effect=[(401, headers, 40), (401, headers, 40)]):
            with self.assertRaises(ValueError):
                self.release.check_ingress("https://edge.example.invalid", "edge", 30)

    def test_real_tls_handshake_hostname_and_expiry(self):
        import http.server
        import shutil
        import ssl
        import subprocess
        import tempfile
        import threading
        from unittest.mock import patch

        if not shutil.which("openssl"):
            self.skipTest("OpenSSL required for disposable TLS fixture")

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                self.send_response(200)
                self.send_header("Strict-Transport-Security", "max-age=31536000")
                self.send_header("Content-Security-Policy", "script-src 'nonce-fixture123'")
                self.end_headers()

            def log_message(self, *args):
                pass

        with tempfile.TemporaryDirectory() as directory:
            key, cert = Path(directory) / "key.pem", Path(directory) / "cert.pem"
            subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes",
                            "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost",
                            "-days", "3", "-keyout", str(key), "-out", str(cert)],
                           check=True, capture_output=True, timeout=15)
            context = ssl.create_default_context(cafile=str(cert))
            server_context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            server_context.load_cert_chain(cert, key)
            with http.server.HTTPServer(("127.0.0.1", 0), Handler) as server:
                server.socket = server_context.wrap_socket(server.socket, server_side=True)
                worker = threading.Thread(target=server.serve_forever, daemon=True)
                worker.start()
                try:
                    port = server.server_port
                    with patch.object(self.release.ssl, "create_default_context", return_value=context):
                        receipt = self.release.check_ingress(f"https://localhost:{port}", "web", 1)
                        self.assertGreaterEqual(receipt["certificateDaysRemaining"], 2)
                        with self.assertRaises(ValueError):
                            self.release.check_ingress(f"https://localhost:{port}", "web", 30)
                        with self.assertRaises(ssl.SSLCertVerificationError):
                            self.release.check_ingress(f"https://127.0.0.1:{port}", "web", 1)
                    with self.assertRaises(ssl.SSLCertVerificationError):
                        self.release.check_ingress(f"https://localhost:{port}", "web", 1)
                finally:
                    server.shutdown()
                    worker.join(timeout=5)
