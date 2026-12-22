import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from uuid import uuid4

from oem_check import check


def encode(data):
    return json.dumps(data).encode()


class OemCheckTests(unittest.TestCase):
    def setUp(self):
        def new_id():
            return str(uuid4())

        source = dict(protocol="modbus-tcp", sourceRef="tank.pressure", unit="kPa")
        self.channel = dict(**source, id=new_id(), assetId=new_id(), code="P1", sourceKind="fixture",
                            minIntervalSeconds=2, approvedRevision=new_id())
        self.settings = dict(unitId=1, register=100, registerTable="input", registerFormat="u16", scale=0.1)
        self.signal = dict(**source, key="pressure", label="Pressure", settings=json.dumps(self.settings))
        self.identity = dict(vendor="Example", productCode="P1", firmwareRevision="1.0", manualReference="M2")
        profile = dict(profileId=new_id(), profileRevision=new_id(), revision=1,
                       manufacturer="Example OEM", model="Pressure 1", approvalReference="APP-1")
        self.document = dict(**profile, schemaVersion=1, kind="oem-documentation", readOnly=True,
                             reference="DOC-1", parameters=[], signals=[self.signal])
        self.policy = dict(**profile, assetId=self.channel["assetId"], signalKey="pressure",
                           endpoint="127.0.0.1:1502", channel=self.channel, identity=self.identity)
        self.mapping = dict(**source, **self.settings, sourceKind="fixture", endpoint=self.policy["endpoint"],
                            oem=dict(**self.identity, channelId=self.channel["id"],
                                     approvedRevision=self.channel["approvedRevision"]))

    def inputs(self):
        export = encode(self.document)
        return export, encode(dict(self.policy, exportSha256=hashlib.sha256(export).hexdigest())), encode([self.mapping])

    def test_all_native_formats_and_defaults(self):
        for fmt in ("u16", "i16", "u32-be", "i32-be", "f32-be", "u32-word-swap", "i32-word-swap", "f32-word-swap"):
            for table in ("input", "holding"):
                self.signal["settings"] = json.dumps(dict(self.settings, registerFormat=fmt, registerTable=table))
                self.mapping.update(registerFormat=fmt, registerTable=table)
                check(*self.inputs(), "pressure")
        del self.mapping["registerFormat"], self.mapping["registerTable"]
        self.signal["settings"] = json.dumps(self.settings)
        check(*self.inputs(), "pressure")

    def test_invalid_even_if_map_and_export_agree(self):
        for changes in (dict(unitId=0), dict(unitId=248), dict(register=True), dict(register=-1),
                        dict(register=65535, registerFormat="i32-be"), dict(registerFormat="u64"),
                        dict(registerTable="coils"), dict(scale=True), dict(scale=0), dict(scale=1.1e9)):
            self.signal["settings"] = json.dumps(dict(self.settings, **changes))
            self.mapping.update(self.settings)
            self.mapping.update(changes)
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                check(*self.inputs(), "pressure")

    def test_metadata_mismatches(self):
        for target, changes in (
            (self.mapping, dict(scale=0.2, sourceKind="measured", sourceRef="other",
                                unit="Pa", endpoint="127.0.0.1:500", broker={}, extra=True)),
            (self.mapping, dict(unitId=2, register=101, registerFormat="i16", registerTable="holding")),
            (self.policy, dict(model="other", manufacturer="other", revision=2, approvalReference="other",
                               profileId=str(uuid4()), profileRevision=str(uuid4()), assetId=str(uuid4()))),
            (self.mapping["oem"], dict(channelId=str(uuid4()), approvedRevision=str(uuid4()),
                                       **dict.fromkeys(self.identity, "other"))),
            (self.channel, dict(approvedRevision=None, minIntervalSeconds=0, lifecycle="retired", unit="Pa")),
            (self.document, dict(readOnly=False, schemaVersion=True, signals=[self.signal, self.signal])),
        ):
            for field, replacement in changes.items():
                original = target.copy()
                target[field] = replacement
                with self.subTest(field=field), self.assertRaises(ValueError):
                    check(*self.inputs(), "pressure")
                target.clear()
                target.update(original)

    def test_scope_digest_ambiguity_and_precision(self):
        export, policy, mapping = self.inputs()
        for args in ((export+b" ", policy, mapping, "pressure"),
                     (export, policy, mapping, "wrong"),
                     (export, policy, encode([self.mapping]*2), "pressure"),
                     (export, policy, mapping.replace(b'0.1', b'0.1000000000000000001', 1), "pressure")):
            with self.assertRaises(ValueError):
                check(*args)
        self.signal["settings"] = '{"scale": 1,' + json.dumps(self.settings)[1:]
        with self.assertRaises(ValueError):
            check(*self.inputs(), "pressure")

    def test_local_source_identity_includes_protocol(self):
        export, policy, _ = self.inputs()
        mqtt = dict(self.mapping, protocol="mqtt")
        # A source name can be reused by a different transport.
        for mappings in ([mqtt, self.mapping], [self.mapping, mqtt]):
            check(export, policy, encode(mappings), "pressure")
        for mappings in ([mqtt], [mqtt, mqtt, self.mapping], [self.mapping, self.mapping, mqtt]):
            with self.assertRaises(ValueError):
                check(export, policy, encode(mappings), "pressure")

    def test_cli_private_inputs_and_safe_output(self):
        with tempfile.TemporaryDirectory() as tmp:
            cmd = [sys.executable, "-B", str(Path(__file__).with_name("oem_check.py")), "--signal", "pressure"]

            def run():
                return subprocess.run(cmd, capture_output=True, text=True, timeout=5)

            for name, raw in zip(("export", "policy", "connections"), self.inputs()):
                file = Path(tmp) / name
                file.write_bytes(raw)
                file.chmod(0o600)
                cmd.extend(["--"+name, str(file)])
            self.assertEqual(run().returncode, 0)
            file.chmod(0o644)
            self.assertNotEqual(run().returncode, 0)
            file.chmod(0o600)
            file.write_bytes(encode([{**self.mapping, "protocol": "custom", "password": "never-print"}]))
            result = run()
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("local connection missing", result.stderr.lower())
            for private in ("never-print", tmp, self.mapping["endpoint"], "Traceback"):
                self.assertNotIn(private, result.stderr+result.stdout)
            cmd.extend(["--unexpected", "never-print"])
            self.assertNotIn("never-print", run().stderr)
