import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import unittest
import uuid

SCRIPT = Path(__file__).resolve().parents[2] / "deploy/provider_setup.py"
MOUNT = "/run/axonforge/integrations/"


class ProviderSetupTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.directory = self.root / "integrations"
        self.directory.mkdir(mode=0o700)
        self.config = self.directory / "config.json"
        self.patch = self.root / "additions.json"
        # Exercise only stat checks, with no usable credentials.
        for name in ("product", "studio", "usage", "second"):
            with (self.directory / name).open("xb") as stream:
                stream.truncate(64)
            (self.directory / name).chmod(0o600)
        self.scope = {"OrganizationId": str(uuid.uuid4()), "WorkspaceId": str(uuid.uuid4())}
        self.commercial = {
            "Enabled": True, "DirectoryEnabled": True, "BaseUrl": "https://core.example.invalid",
            "FeatureCode": "axonforge.capture", "UsageDeliveryEnabled": True,
            "UsageMetricCode": "axonforge.samples", "UsageStartUtc": "2026-01-01T00:00:00Z",
            "Mappings": [{**self.scope, "TenantId": str(uuid.uuid4()), "KeyFile": MOUNT + "product",
                          "UsageReadTokenFile": MOUNT + "usage"}]}
        self.studio = {
            "Enabled": True, "BaseUrl": "https://studio.example.invalid",
            "ResultsEnabled": True, "LaunchEnabled": True,
            "Mappings": [{**self.scope, "ProviderWorkspaceId": str(uuid.uuid4()),
                          "ExternalOrganizationId": "org-01", "TokenFile": MOUNT + "studio"}]}
        self.data = {"Commercial": self.commercial, "Simvora": self.studio,
                     "CorePlatform": {"Enabled": True, "BaseUrl": "https://core.example.invalid",
                                      "Mappings": [{**self.scope, "TenantPublicId": "tenant-01"}]}}

    def invoke(self, mode, success=True, raw=None):
        cmd = [sys.executable, str(SCRIPT), mode, str(self.directory)]
        if mode != "check":
            self.patch.write_text(raw if raw is not None else json.dumps(self.data), encoding="utf-8")
            cmd.append(str(self.patch))
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=10)
        self.assertEqual(result.returncode, 0 if success else 2, result.stderr)
        for value in ("sentinel-sensitive", self.scope["WorkspaceId"], MOUNT, str(self.root)):
            self.assertNotIn(value, result.stdout + result.stderr)
        if not success:
            self.assertFalse(result.stdout)
            self.assertNotIn("Traceback", result.stderr)
            return None
        return json.loads(result.stdout)

    def test_controlled_rotation_preserves_scope_and_requires_restart(self):
        self.invoke("apply")
        original = self.config.read_bytes()
        self.data = {"rotations": [{"provider": "Commercial", **self.scope,
                     "field": "KeyFile", "expected": MOUNT + "product",
                     "replacement": MOUNT + "second"}]}
        preview = self.invoke("rotate-preview")
        self.assertTrue(preview["changed"])
        self.assertEqual(preview["rotationCount"], 1)
        self.assertTrue(preview["restartRequired"])
        self.assertEqual(original, self.config.read_bytes())
        self.assertTrue(self.invoke("rotate-apply")["changed"])
        expected = json.loads(original)
        expected["Commercial"]["Mappings"][0]["KeyFile"] = MOUNT + "second"
        self.assertEqual(expected, json.loads(self.config.read_bytes()))
        self.assertTrue((self.directory / "product").exists())
        self.invoke("rotate-apply", False)
        self.assertEqual(expected, json.loads(self.config.read_bytes()))

    def test_rotation_rejects_reuse_scope_changes_and_partial_transactions(self):
        self.invoke("apply")
        original = self.config.read_bytes()
        first = {"provider": "Commercial", **self.scope, "field": "KeyFile",
                 "expected": MOUNT + "product", "replacement": MOUNT + "second"}
        for changes in ([first | {"replacement": MOUNT + "studio"}],
                        [first | {"replacement": MOUNT + "product"}],
                        [first | {"WorkspaceId": str(uuid.uuid4())}],
                        [first | {"field": "TenantId"}],
                        [first | {"replacement": MOUNT + "../outside"}],
                        [first | {"expected": MOUNT + "second"}],
                        [first, first],
                        [first, first | {"provider": "Simvora"}]):
            with self.subTest(changes=changes):
                self.data = {"rotations": changes}
                self.invoke("rotate-apply", False)
                self.assertEqual(original, self.config.read_bytes())
        (self.directory / "second").chmod(0o644)
        self.data = {"rotations": [first]}
        self.invoke("rotate-apply", False)
        self.assertEqual(original, self.config.read_bytes())

    def test_rotation_can_update_multiple_fields_but_never_reuse_old_names(self):
        self.invoke("apply")
        first = {"provider": "Commercial", **self.scope, "field": "KeyFile",
                 "expected": MOUNT + "product", "replacement": MOUNT + "second"}
        other = self.directory / "new-studio"
        other.write_bytes(b"fixture-only")
        other.chmod(0o600)
        second = {"provider": "Simvora", **self.scope, "field": "TokenFile",
                  "expected": MOUNT + "studio", "replacement": MOUNT + "product"}
        original = self.config.read_bytes()
        self.data = {"rotations": [first, second]}
        self.invoke("rotate-apply", False)
        self.assertEqual(original, self.config.read_bytes())
        second["replacement"] = MOUNT + "new-studio"
        report = self.invoke("rotate-apply")
        self.assertEqual(report["rotationCount"], 2)
        self.assertEqual(json.loads(self.config.read_bytes())["Simvora"]["Mappings"][0]["TokenFile"],
                         MOUNT + "new-studio")

    def test_rotation_rejects_symlinks_and_hardlinks(self):
        self.invoke("apply")
        original = self.config.read_bytes()
        target = self.directory / "link"
        first = {"provider": "Commercial", **self.scope, "field": "KeyFile",
                 "expected": MOUNT + "product", "replacement": MOUNT + "link"}
        self.data = {"rotations": [first]}
        target.symlink_to(self.directory / "second")
        self.invoke("rotate-apply", False)
        target.unlink()
        os.link(self.directory / "second", target)
        self.invoke("rotate-apply", False)
        self.assertEqual(original, self.config.read_bytes())

    def test_preview_new_config_apply_check_and_idempotent_repeat(self):
        self.assertTrue(self.invoke("preview")["changed"])
        self.assertFalse(self.config.exists())
        self.assertTrue(self.invoke("apply")["changed"])
        self.assertEqual(stat.S_IMODE(self.config.stat().st_mode), 0o600)
        self.assertEqual(json.loads(self.config.read_bytes()), self.data)
        inode = self.config.stat().st_ino
        self.assertFalse(self.invoke("apply")["changed"])
        self.assertEqual(inode, self.config.stat().st_ino)
        report = self.invoke("check")
        self.assertEqual(report["mappingCounts"], {"Commercial": 1, "CorePlatform": 1, "Simvora": 1})
        self.assertEqual(report["liveVerification"], "not-performed")

    def test_add_without_replacing_unrelated_sections_or_rebinding_existing_scope(self):
        existing = {"Email": {"Enabled": False, "Sender": "sentinel-sensitive"}}
        self.config.write_text(json.dumps(existing))
        self.config.chmod(0o640)
        self.invoke("apply")
        first = self.commercial["Mappings"][0]
        second = {**first, "WorkspaceId": str(uuid.uuid4()), "TenantId": str(uuid.uuid4()),
                  "KeyFile": MOUNT + "second"}
        del second["UsageReadTokenFile"]
        self.data = {"Commercial": {"Mappings": [second]}}
        self.invoke("apply")
        original = self.config.read_bytes()
        self.assertEqual(json.loads(original)["Commercial"]["Mappings"], [first, second])
        self.assertEqual(json.loads(original)["Email"], existing["Email"])
        self.assertEqual(stat.S_IMODE(self.config.stat().st_mode), 0o640)
        for bad in ({**second, "TenantId": str(uuid.uuid4())},
                    {**second, "WorkspaceId": str(uuid.uuid4())}):
            self.data = {"Commercial": {"Mappings": [bad]}}
            self.invoke("apply", False)
            self.assertEqual(self.config.read_bytes(), original)
        self.data = {"Commercial": {"BaseUrl": "https://different.example.invalid", "Mappings": [first]}}
        self.invoke("apply", False)
        self.assertEqual(self.config.read_bytes(), original)

    def test_scheduled_usage_capacity_bounds(self):
        self.commercial["ScheduledUsageDeliveryEnabled"] = True
        for batch, parallel in ((0, 1), (7, 1), (4, 5), (1, 2), (4, 0),
                                (True, 1), (4, False), ("3", 1)):
            with self.subTest(batch=batch, parallel=parallel):
                self.commercial.update(ScheduledUsageWorkspacesPerCycle=batch,
                                       ScheduledUsageParallelism=parallel)
                self.invoke("apply", False)
                self.assertFalse(self.config.exists())
        self.commercial.update(ScheduledUsageWorkspacesPerCycle=6, ScheduledUsageParallelism=3)
        self.invoke("apply")
        self.invoke("check")
        self.assertEqual(json.loads(self.config.read_bytes()), self.data)

    def test_product_pin_is_exact_and_cannot_be_rebound(self):
        for code in ("", None, True, "AxonForge", "AXONFORGE ", "DIFFERENT", ["AXONFORGE"]):
            with self.subTest(code=code):
                self.commercial["ProductCode"] = code
                self.invoke("apply", False)
                self.assertFalse(self.config.exists())
        self.commercial["ProductCode"] = "AXONFORGE"
        self.invoke("apply")
        previous = self.config.read_bytes()
        self.data = {"Commercial": {"ProductCode": "axonforge"}}
        self.invoke("apply", False)
        self.assertEqual(previous, self.config.read_bytes())

    def test_explicit_legacy_code_and_implicit_production_pin(self):
        self.commercial["ProductCode"] = "axonforge"
        self.invoke("preview")
        self.commercial.pop("ProductCode")
        self.invoke("apply")
        self.data = {"Commercial": {"ProductCode": "axonforge"}}
        self.invoke("apply", False)
        self.data["Commercial"]["ProductCode"] = "AXONFORGE"
        self.invoke("apply")
        self.invoke("check")

    def test_existing_scopes_can_opt_in_to_reconciliation_and_results(self):
        token = self.commercial["Mappings"][0].pop("UsageReadTokenFile")
        self.studio["ResultsEnabled"] = False
        self.invoke("apply")
        self.studio["ResultsEnabled"] = True
        self.commercial["Mappings"][0]["UsageReadTokenFile"] = token
        self.assertTrue(self.invoke("preview")["changed"])
        self.assertTrue(self.invoke("apply")["changed"])
        self.assertEqual(json.loads(self.config.read_bytes()), self.data)

    def test_invalid_origin_flags_mapping_and_utc_cutoff_never_persist(self):
        for section, name, value in (
                (self.commercial, "BaseUrl", "http://core.example.invalid"),
                (self.commercial, "BaseUrl", "https://sentinel-sensitive@core.example.invalid"),
                (self.studio, "BaseUrl", "https://studio.example.invalid/not-an-origin"),
                (self.studio, "BaseUrl", "https://[::1]suffix"),
                (self.commercial, "UsageStartUtc", "2026-01-01T06:00:00+06:00"),
                (self.commercial, "UsageMetricCode", "other.capture"),
                (self.commercial, "UsageDeliveryEnabled", False),
                (self.studio, "LaunchEnabled", "true"),
                (self.studio["Mappings"][0], "ProviderWorkspaceId", "catalog-only"),
                (self.studio["Mappings"][0], "ExternalOrganizationId", ""),
                (self.commercial["Mappings"][0], "WorkspaceId", str(uuid.UUID(int=0))),
                (self.commercial["Mappings"][0], "UsageReadTokenFile", MOUNT + "product")):
            with self.subTest(name=name):
                previous = section[name]
                section[name] = value
                self.invoke("apply", False)
                self.assertFalse(self.config.exists())
                section[name] = previous

    def test_duplicate_keys_inline_credentials_overrides_and_overflow_rejected(self):
        for raw in ('{"Simvora":{},"simvora":{}}', '{"Email":{"Password":"sentinel-sensitive"}}',
                    '{"Simvora":{"Token":"sentinel-sensitive"}}', '{"Commercial:Enabled":true}',
                    '{"Commercial":{"Mappings":[' + " " * 131072 + ']}}', '[]', '{}'):
            self.invoke("apply", False, raw)
            self.assertFalse(self.config.exists())

    def test_reject_unmounted_missing_insecure_or_multiply_linked_secret_files(self):
        (self.directory / "linked").symlink_to(self.directory / "product")
        for path in ("/tmp/key", MOUNT + "../key", MOUNT + "missing", MOUNT + "linked", MOUNT + "config.json"):
            self.commercial["Mappings"][0]["KeyFile"] = path
            self.invoke("apply", False)
        self.commercial["Mappings"][0]["KeyFile"] = MOUNT + "product"
        product = self.directory / "product"
        product.chmod(0o644)
        self.invoke("apply", False)
        product.chmod(0o600)
        os.link(product, self.root / "copy")
        self.invoke("apply", False)
        self.assertFalse(self.config.exists())

    def test_check_rejects_missing_config_and_apply_refuses_symlink(self):
        self.invoke("check", False)
        other = self.root / "other"
        other.write_bytes(b"{}")
        other.chmod(0o600)
        self.config.symlink_to(other)
        self.invoke("apply", False)
        self.assertEqual(other.read_bytes(), b"{}")

    def test_locked_mount_blocks_writes(self):
        import fcntl
        fd = os.open(self.directory, os.O_RDONLY | os.O_DIRECTORY)
        try:
            fcntl.flock(fd, fcntl.LOCK_EX)
            self.invoke("apply", False)
            self.assertFalse(self.config.exists())
        finally:
            os.close(fd)

    def test_existing_secret_reference_is_not_reassigned_to_another_provider(self):
        for existing in ({"Email": {"PasswordFile": MOUNT + "product"}},
                         {"Email": {"Password": "sentinel-sensitive"}},
                         {"Edge": {"SigningKeyPath": MOUNT + "studio"}},
                         {"FederatedIdentity": {"SecretFile": MOUNT + "usage"}},
                         {"Email": {"nested": [[[[[[[[[[[[0]]]]]]]]]]]]}}):
            self.config.write_text(json.dumps(existing))
            self.config.chmod(0o600)
            with self.subTest(section=next(iter(existing))):
                self.invoke("apply", False)
                self.assertEqual(json.loads(self.config.read_bytes()), existing)


    def test_existing_operational_settings_preserved_and_audit_signing_key_is_dedicated(self):
        audit_key = self.directory / "audit-key.pem"
        audit_key.write_text("fixture metadata only")
        audit_key.chmod(0o600)
        existing = {
            "Email": {"Enabled": True},
            "OperationalAlerts": {"Enabled": True, "IntervalMinutes": 5, "EscalationMinutes": 30},
            "AuditExport": {"SigningKeyFile": MOUNT + audit_key.name},
        }
        self.config.write_text(json.dumps(existing))
        self.config.chmod(0o600)
        self.invoke("apply")
        current = json.loads(self.config.read_bytes())
        for key, value in existing.items():
            self.assertEqual(current[key], value)
        self.invoke("check")
        audit_key.chmod(0o640)
        self.invoke("check", False)
        audit_key.chmod(0o600)
        current["AuditExport"]["SigningKeyFile"] = MOUNT + "product"
        self.config.write_text(json.dumps(current))
        self.invoke("check", False)
        current["AuditExport"] = existing["AuditExport"]
        current["OperationalAlerts"]["EscalationMinutes"] = 1
        self.config.write_text(json.dumps(current))
        self.invoke("check", False)
