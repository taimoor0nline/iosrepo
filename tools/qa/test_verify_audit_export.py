import base64
import hashlib
import json
import shutil
import subprocess
import tempfile
import unittest
import uuid
from pathlib import Path
from verify_audit_export import verify


@unittest.skipUnless(shutil.which("openssl"), "OpenSSL is required")
class AuditExportVerificationTests(unittest.TestCase):
    def test_independent_verification_and_rejection(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            private, public, data, sig, envelope_path = [root / name for name in ("private.pem", "public.pem", "data", "sig", "export.json")]
            subprocess.run(["openssl", "ecparam", "-name", "prime256v1", "-genkey", "-noout", "-out", str(private)], check=True)
            subprocess.run(["openssl", "pkey", "-in", str(private), "-pubout", "-out", str(public)], check=True)
            der = subprocess.check_output(["openssl", "pkey", "-pubin", "-in", str(public), "-pubout", "-outform", "DER"])
            org, work = str(uuid.uuid4()), str(uuid.uuid4())
            payload = {"schemaVersion": 1, "exportId": str(uuid.uuid4()), "organizationId": org, "workspaceId": work,
                       "from": "2026-01-01", "to": "2026-01-01", "events": []}
            data.write_bytes(json.dumps(payload, separators=(",", ":")).encode())
            subprocess.run(["openssl", "dgst", "-sha256", "-sign", str(private), "-out", str(sig), str(data)], check=True)
            envelope = {"schemaVersion": 1, "algorithm": "ECDSA-P256-SHA256-DER", "keyId": hashlib.sha256(der).hexdigest(),
                        "payload": base64.b64encode(data.read_bytes()).decode(), "signature": base64.b64encode(sig.read_bytes()).decode()}
            envelope_path.write_text(json.dumps(envelope))
            self.assertEqual(verify(envelope_path, public, org, work)["exportId"], payload["exportId"])
            with self.assertRaises(ValueError):
                verify(envelope_path, public, org, str(uuid.uuid4()))
            envelope["payload"] = base64.b64encode(data.read_bytes() + b" ").decode()
            envelope_path.write_text(json.dumps(envelope))
            with self.assertRaises(ValueError):
                verify(envelope_path, public, org, work)
            envelope["keyId"] = "0" * 64
            envelope_path.write_text(json.dumps(envelope))
            with self.assertRaises(ValueError):
                verify(envelope_path, public, org, work)
