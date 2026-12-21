import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from license_inventory import collect, verify


class NoticeTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name) / "package"
        self.root.mkdir()
        (self.root / "LICENSE-MIT").write_bytes(b"License bytes\r\n")
        self.output = Path(temp.name) / "bundle.zip"
        self.package = {"name": "example", "version": "0.1.0", "source": "registry",
                        "manifest_path": str(self.root / "Cargo.toml"), "license": "MIT"}
        self.metadata = {"packages": [self.package]}

    def test_preserves_original_notice_bytes_without_copying_arbitrary_sources(self):
        (self.root / "secret.rs").write_bytes(b"not a notice")
        self.assertEqual(collect(self.metadata, self.output), 1)
        self.assertEqual(verify(self.metadata, self.output), 1)
        with zipfile.ZipFile(self.output) as z:
            self.assertEqual(z.read("example-0.1.0/LICENSE-MIT"), b"License bytes\r\n")
            self.assertNotIn("example-0.1.0/secret.rs", z.namelist())
            self.assertEqual(json.loads(z.read("inventory.json"))["licenseClearance"], "not-established")

    def test_rejects_changes_to_notices_metadata_or_bundle_members(self):
        collect(self.metadata, self.output)
        license_file = self.root / "LICENSE-MIT"
        license_file.write_bytes(b"Modified text\r\n")
        with self.assertRaises(ValueError):
            verify(self.metadata, self.output)
        license_file.write_bytes(b"License bytes\r\n")
        with self.assertRaises(ValueError):
            verify({"packages": [dict(self.package, license="BSD-3-Clause")]}, self.output)
        with zipfile.ZipFile(self.output, "a") as z:
            z.writestr("other", b"Unlisted")
        with self.assertRaises(ValueError):
            verify(self.metadata, self.output)

    def test_unsafe_or_ambiguous_package_paths_fail(self):
        for packages in ([dict(self.package, name="../wrong")], [dict(self.package, version="v\\bad")],
                         [self.package, dict(self.package, source="second")], []):
            with self.subTest(packages=packages), self.assertRaises(ValueError):
                collect({"packages": packages}, self.output)
            self.assertFalse(self.output.exists())

    def test_missing_notice_is_recorded_for_review(self):
        (self.root / "LICENSE-MIT").unlink()
        (self.root / "NOTICE").symlink_to(Path(self.root.parent) / "outside")
        (self.root.parent / "outside").write_bytes(b"External notice")
        collect(self.metadata, self.output)
        with zipfile.ZipFile(self.output) as z:
            self.assertEqual(z.namelist(), ["inventory.json"])
            self.assertEqual(json.loads(z.read("inventory.json"))["missingNoticeFiles"], 1)

    def test_declared_license_file_cannot_be_silently_omitted(self):
        (self.root.parent / "outside").write_bytes(b"External bytes")
        (self.root / "empty").touch()
        (self.root / "linked").symlink_to(self.root / "LICENSE-MIT")
        for path in ["empty", "missing", "../outside", "linked"]:
            with self.subTest(path=path), self.assertRaises(ValueError):
                collect({"packages": [dict(self.package, license_file=path)]}, self.output)
            self.assertFalse(self.output.exists())
        self.package["license_file"] = "LICENSE-MIT"
        self.assertEqual(collect(self.metadata, self.output), 1)
        self.assertEqual(verify(self.metadata, self.output), 1)

    def test_reject_case_collisions_for_portable_bundles(self):
        (self.root / "license-mit").write_bytes(b"Other text")
        if len(list(self.root.iterdir())) < 2:
            self.skipTest("case-insensitive filesystem")
        with self.assertRaises(ValueError):
            collect(self.metadata, self.output)
        self.assertFalse(self.output.exists())
