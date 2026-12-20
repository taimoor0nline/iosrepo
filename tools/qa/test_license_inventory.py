import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from license_inventory import collect


class NoticeTests(unittest.TestCase):
    def test_preserves_original_notice_bytes_without_copying_arbitrary_sources(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "package"
            root.mkdir()
            (root / "LICENSE-MIT").write_bytes(b"License bytes\r\n")
            (root / "secret.rs").write_bytes(b"not a notice")
            output = Path(temp) / "bundle.zip"
            self.assertEqual(collect({"packages": [{"name": "example", "version": "0.1.0", "source": "registry",
                "manifest_path": str(root / "Cargo.toml"), "license": "MIT"}]}, output), 1)
            with zipfile.ZipFile(output) as z:
                self.assertEqual(z.read("example-0.1.0/LICENSE-MIT"), b"License bytes\r\n")
                self.assertNotIn("example-0.1.0/secret.rs", z.namelist())
                self.assertEqual(json.loads(z.read("inventory.json"))["licenseClearance"], "not-established")
