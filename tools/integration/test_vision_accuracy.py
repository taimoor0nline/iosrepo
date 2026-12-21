"""Synthetic classification decisions only. No camera, image or model is used."""
import datetime as dt
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from vision_accuracy import evaluate


def encode(value):
    return json.dumps(value).encode()


def digest(data):
    return hashlib.sha256(data).hexdigest()


class AccuracyTests(unittest.TestCase):
    def setUp(self):
        self.now = dt.datetime.now(dt.timezone.utc)
        scope = {"projectId": "11111111-1111-4111-8111-111111111111",
                 "profileRevision": "22222222-2222-4222-8222-222222222222",
                 "cameraId": "fixture-camera", "consentReference": "fixture-consent"}
        binding = scope | {"providerId": "fixture-provider", "modelId": "fixture-model",
                           "modelVersion": "v1", "modelSha256": digest(b"fixture-only")}

        def stamp(hours):
            return (self.now + dt.timedelta(hours=hours)).strftime("%Y-%m-%dT%H:%M:%SZ")

        self.config = encode(binding | {"approvedFrom": stamp(-2), "consentUntil": stamp(2)})
        self.frames = [digest(f"fixture-{n}".encode()) for n in range(7)]
        expected = ["pass"] * 4 + ["fail"] * 3
        predicted = ["pass", "pass", "fail", "blocked", "pass", "fail", "fail"]
        self.labels = scope | {"sourceKind": "fixture", "schemaVersion": 1,
                               "datasetReference": "fixture-01", "reviewReference": "fixture-review",
                               "labels": dict(zip(self.frames, expected))}
        self.reports = [binding | {"frameSha256": frame, "externalResultId": f"fixture-{n}",
                                   "occurredAt": stamp(-1), "findingReference": "private-finding",
                                   "outcome": predicted[n]} for n, frame in enumerate(self.frames)]
        self.plan = {"schemaVersion": 1, "sourceKind": "fixture", "configSha256": digest(self.config),
                     "labelsSha256": digest(encode(self.labels)), "minSamplesPerClass": 3,
                     "minAccuracyBps": 5714, "minCoverageBps": 8571,
                     "minPassRecallBps": 5000, "minFailRecallBps": 6666}

    def check(self, *, reports=None, labels=None, plan=None):
        return evaluate(self.config, encode(self.plan if plan is None else plan),
                        encode(self.labels if labels is None else labels),
                        encode(self.reports if reports is None else reports), self.now)

    def test_frames_join_by_digest_and_blocked_counts_as_incorrect(self):
        result = self.check(reports=self.reports[::-1])
        self.assertEqual(result["sourceKind"], "fixture")
        self.assertEqual(result["confusionMatrix"], {"pass": {"pass": 2, "fail": 1, "blocked": 1},
                                                     "fail": {"pass": 1, "fail": 2, "blocked": 0}})
        self.assertEqual(result["sampleCount"], 7)
        self.assertEqual(result["accuracy"], 4 / 7)
        self.assertEqual(result["coverage"], 6 / 7)
        self.assertEqual(result["perClass"]["pass"],
                         {"support": 4, "predicted": 3, "precision": 2 / 3, "recall": 0.5, "f1": 4 / 7})
        self.assertEqual(result["perClass"]["fail"]["recall"], 2 / 3)
        self.assertTrue(result["thresholdsMet"])
        self.assertEqual(result["failedRequirements"], [])
        self.assertEqual(result["modelSha256"], self.reports[0]["modelSha256"])
        self.assertEqual(result["inputSha256"]["reports"], digest(encode(self.reports[::-1])))
        self.assertNotIn(self.frames[0], str(result))

    def test_each_threshold_is_exact_and_inclusive(self):
        for name in ("minSamplesPerClass", "minAccuracyBps", "minCoverageBps",
                     "minPassRecallBps", "minFailRecallBps"):
            with self.subTest(name=name):
                result = self.check(plan=self.plan | {name: self.plan[name] + 1})
                self.assertFalse(result["thresholdsMet"])
                self.assertEqual(result["failedRequirements"], [name])

    def test_abstentions_cannot_inflate_performance(self):
        result = self.check(reports=[r | {"outcome": "blocked"} for r in self.reports])
        self.assertEqual((result["coverage"], result["accuracy"]), (0, 0))
        for metrics in result["perClass"].values():
            self.assertIsNone(metrics["precision"])
            self.assertEqual((metrics["recall"], metrics["f1"]), (0, 0))
        self.assertFalse(result["thresholdsMet"])

    def test_missing_extra_unmatched_and_duplicate_reports_are_rejected(self):
        first, *rest = self.reports
        invalid = [[], rest, self.reports + [first], [rest[0], *rest],
                   [first | {"frameSha256": "e" * 64}, *rest],
                   [first | {"externalResultId": rest[0]["externalResultId"]}, *rest]]
        for reports in invalid:
            with self.assertRaises(ValueError):
                self.check(reports=reports)

    def test_model_scope_and_current_consent_are_required_for_every_prediction(self):
        for change in ({"modelSha256": "e" * 64}, {"providerId": "other"}, {"cameraId": "other"},
                       {"outcome": "unknown"}, {"occurredAt": "2020-01-01T00:00:00Z"}, {"extra": True}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.check(reports=self.reports[:-1] + [self.reports[-1] | change])
        self.now += dt.timedelta(days=1)
        with self.assertRaises(ValueError):
            self.check()

    def test_independent_label_scope_support_and_class_values_are_required(self):
        frames = self.labels["labels"]
        for changes in ({"labels": {}}, {"labels": dict.fromkeys(frames, "pass")},
                        {"labels": frames | {self.frames[1]: "blocked"}}, {"sourceKind": "held-out"},
                        {"reviewReference": ""}, {"cameraId": "other"}, {"schemaVersion": True}):
            labels = self.labels | changes
            with self.subTest(change=list(changes)), self.assertRaises(ValueError):
                self.check(labels=labels, plan=self.plan | {"labelsSha256": digest(encode(labels))})

    def test_exact_file_pins_and_bounded_integer_requirements(self):
        for key, value in (("configSha256", "a" * 64), ("labelsSha256", "b" * 64),
                           ("minSamplesPerClass", 0), ("minSamplesPerClass", 5001),
                           ("minAccuracyBps", True), ("minCoverageBps", 10001),
                           ("minFailRecallBps", 0), ("minPassRecallBps", 5000.0), ("other", 1)):
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.check(plan=self.plan | {key: value})

    def test_cli_distinguishes_scores_from_invalid_private_evidence(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            args = [sys.executable, str(Path(__file__).with_name("vision_accuracy.py"))]
            for name, data in (("config", self.config), ("labels", encode(self.labels)),
                               ("plan", encode(self.plan)), ("reports", encode(self.reports))):
                path = root / name
                path.write_bytes(data)
                path.chmod(0o600)
                args.extend(["--" + name, str(path)])
            result = subprocess.run(args, capture_output=True, check=True)
            self.assertTrue(json.loads(result.stdout)["thresholdsMet"])
            self.assertNotIn(b"private-finding", result.stdout)
            (root / "plan").write_bytes(encode(self.plan | {"minAccuracyBps": 10000}))
            result = subprocess.run(args, capture_output=True)
            self.assertEqual(result.returncode, 1)
            self.assertFalse(json.loads(result.stdout)["thresholdsMet"])
            for mode, data in ((0o644, encode(self.reports)), (0o600, encode(self.reports).replace(
                    b'{"projectId"', b'{"projectId":"private-finding","projectId"', 1))):
                (root / "reports").write_bytes(data)
                (root / "reports").chmod(mode)
                result = subprocess.run(args, capture_output=True)
                self.assertEqual(result.returncode, 2)
                self.assertEqual(result.stdout, b"")
                self.assertNotIn(b"private-finding", result.stderr)


if __name__ == "__main__":
    unittest.main()
