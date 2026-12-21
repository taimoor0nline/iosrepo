import datetime as dt
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from vision_report import convert

NOW = dt.datetime(2026, 1, 1, 12, tzinfo=dt.timezone.utc)
BINDING = {
    "projectId": "11111111-1111-1111-1111-111111111111",
    "profileRevision": "22222222-2222-2222-2222-222222222222",
    "cameraId": "camera01", "consentReference": "approval01",
    "providerId": "provider01", "modelId": "model01", "modelVersion": "v2", "modelSha256": "1" * 64
}
POLICY = BINDING | {"approvedFrom": "2026-01-01T00:00:00Z", "consentUntil": "2026-01-02T00:00:00Z"}
RESULT = BINDING | {"externalResultId": "result-01", "findingReference": "ref-01", "outcome": "blocked",
                    "frameSha256": "2" * 64, "occurredAt": "2026-01-01T11:00:00Z"}


class VisionTests(unittest.TestCase):
    def test_bound_reports_preserve_outcomes_and_match_inspection_import_shape(self):
        codes = set()
        for outcome in ("pass", "fail", "blocked"):
            report = convert(POLICY, RESULT | {"outcome": outcome}, NOW)
            self.assertEqual(set(report), {"projectId", "profileRevision", "schemaVersion", "resultKind", "code",
                                           "name", "externalResultId", "summary", "outcome", "occurredAt"})
            self.assertEqual((report["resultKind"], report["schemaVersion"], report["outcome"]),
                             ("inspection", 1, outcome))
            self.assertIn(POLICY["modelSha256"], report["summary"])
            self.assertIn(RESULT["frameSha256"], report["summary"])
            self.assertRegex(report["code"], "^[a-z0-9-]{1,64}$")
            codes.add(report["code"])
        self.assertEqual(len(codes), 1)
        longest = {k: "a" * 32 for k in ["cameraId", "consentReference", "providerId", "modelId", "modelVersion"]}
        longest_report = convert(POLICY | longest, RESULT | longest | {"findingReference": "b" * 32}, NOW)
        self.assertLessEqual(len(longest_report["summary"]), 500)

    def test_mismatch_stale_results_and_extra_fields_are_rejected(self):
        for key in BINDING:
            with self.subTest(key=key), self.assertRaises(ValueError):
                convert(POLICY, RESULT | {key: "other"}, NOW)
        for changes in ({"frameSha256": "invalid"}, {"outcome": "unknown"}, {"pixels": "x"},
                        {"occurredAt": "2025-12-31T23:59:59Z"}, {"occurredAt": "2026-01-01T13:00:00Z"},
                        {"findingReference": "a\n"}, {"externalResultId": ""}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                convert(POLICY, RESULT | changes, NOW)
        with self.assertRaises(ValueError):
            convert(POLICY, RESULT, NOW + dt.timedelta(days=1))
        with self.assertRaises(ValueError):
            convert(POLICY | {"approvedFrom": "2025-01-01T00:00:00Z"}, RESULT, NOW)

    def test_cli_reads_private_files_and_rejects_duplicate_keys_without_echoing_input(self):
        with tempfile.TemporaryDirectory() as directory:
            config = Path(directory) / "policy.json"
            report = Path(directory) / "report.json"
            now = dt.datetime.now(dt.timezone.utc)
            def stamp(delta):
                return (now + dt.timedelta(hours=delta)).strftime("%Y-%m-%dT%H:%M:%SZ")
            config.write_text(json.dumps(POLICY | {"approvedFrom": stamp(-2), "consentUntil": stamp(2)}))
            report.write_text(json.dumps(RESULT | {"occurredAt": stamp(-1)}))
            config.chmod(0o600)
            report.chmod(0o600)
            cmd = [sys.executable, str(Path(__file__).with_name("vision_report.py")),
                   "--config", str(config), "--report", str(report)]
            self.assertEqual(json.loads(subprocess.check_output(cmd))["outcome"], "blocked")
            report.write_text(report.read_text()[:-1] + ',"modelId":"secret"}')
            failed = subprocess.run(cmd, capture_output=True)
            self.assertNotEqual(failed.returncode, 0)
            self.assertEqual(failed.stdout, b"")
            self.assertNotIn(b"secret", failed.stderr)


if __name__ == "__main__":
    unittest.main()
