"""Synthetic report metadata exercises qualification; no model/camera data is used."""
import datetime as dt
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import camera_inspect
from vision_release import NotEligible, qualify, monitor, selection


def encode(value):
    return json.dumps(value, separators=(",", ":")).encode()


def digest(value):
    return hashlib.sha256(value).hexdigest()


class VisionReleaseTests(unittest.TestCase):
    def setUp(self):
        self.now = dt.datetime.now(dt.timezone.utc)
        self.scope = {"projectId": "11111111-1111-4111-8111-111111111111",
                      "profileRevision": "22222222-2222-4222-8222-222222222222",
                      "cameraId": "synthetic-camera", "consentReference": "synthetic-consent"}
        self.binding = self.scope | {"providerId": "synthetic-provider", "modelId": "synthetic-model",
                                     "modelVersion": "v2", "modelSha256": digest(b"not-a-model")}
        self.policy = encode(self.binding | {"approvedFrom": self.stamp(-3600),
                                             "consentUntil": self.stamp(7200)})
        self.camera = encode(self.scope | {"device": "/dev/v4l/by-id/usb-synthetic",
                                          "captureAllowed": True, "maxDarkPercent": 20,
                                          "maxBrightPercent": 30, "consentUntil": self.stamp(3600)})
        self.baseline = self.evidence("baseline", -300)
        self.review = self.review_for(self.baseline)
        self.selected = self.qualify(self.baseline)

    def stamp(self, offset):
        return (self.now + dt.timedelta(seconds=offset)).isoformat(timespec="microseconds").replace("+00:00", "Z")

    def evidence(self, dataset, offset, *, source="held-out", good=True, thresholds=None):
        frames = [digest(f"{dataset}-{n}".encode()) for n in range(4)]
        expected = ["pass", "pass", "fail", "fail"]
        labels = encode(self.scope | {"schemaVersion": 1, "sourceKind": source,
                                      "datasetReference": dataset, "reviewReference": "labels-review",
                                      "labels": dict(zip(frames, expected))})
        plan = encode({"schemaVersion": 1, "sourceKind": source, "configSha256": digest(self.policy),
                       "labelsSha256": digest(labels), "minSamplesPerClass": 2,
                       "minAccuracyBps": 7500, "minCoverageBps": 10000, "minPassRecallBps": 5000,
                       "minFailRecallBps": 10000} | (thresholds or {}))
        outcomes = expected if good else ["pass", "fail", "pass", "blocked"]
        reports = encode([self.binding | {"externalResultId": f"{dataset}-{i}",
                                          "occurredAt": self.stamp(offset),
                                          "findingReference": "finding", "frameSha256": frame,
                                          "outcome": outcomes[i]} for i, frame in enumerate(frames)])
        return plan, labels, reports

    def review_for(self, evidence, *, camera=True):
        return {"schemaVersion": 1, "revision": 2, "releaseReference": "product-release",
                "approvalReference": "owner-acceptance", "validUntil": self.stamp(1800),
                "inputSha256": dict(zip(("config", "plan", "labels", "reports"),
                                        map(digest, (self.policy, *evidence)))),
                "cameraConfigSha256": digest(self.camera) if camera else None}

    def qualify(self, evidence, review=None, *, camera=True):
        return qualify(self.policy, *evidence, encode(review or self.review_for(evidence, camera=camera)),
                       self.now, camera_bytes=self.camera if camera else None)

    def test_exact_pinned_model_camera_and_review(self):
        self.assertEqual(self.selected["modelVersion"], "v2")
        self.assertEqual(self.selected["cameraId"], self.scope["cameraId"])
        self.assertEqual(self.selected["datasetReference"], "baseline")
        self.assertEqual(self.selected["minimums"]["minFailRecallBps"], 10000)
        self.assertEqual(selection(encode(self.selected), self.now, config_bytes=self.policy,
                                   camera_bytes=self.camera), self.selected)
        self.assertNotIn("device", self.selected)
        self.assertNotIn("frameSha256", self.selected)
        self.assertNotIn("finding", self.selected)

    def test_fixture_or_failed_criteria_cannot_qualify(self):
        for evidence in (self.evidence("fixture", -60, source="fixture"),
                         self.evidence("failed", -60, good=False)):
            with self.assertRaises(NotEligible):
                self.qualify(evidence)

    def test_tampered_evidence_scope_and_consent_rejected(self):
        plan, labels, reports = self.baseline
        for evidence in ((plan + b" ", labels, reports), (plan, labels + b" ", reports),
                         (plan, labels, reports + b" ")):
            with self.assertRaises(ValueError):
                self.qualify(evidence, self.review)
        for review in (self.review | {"validUntil": self.stamp(7201)},
                       self.review | {"validUntil": self.stamp(3601)},
                       self.review | {"revision": True}, self.review | {"approvalReference": ""}):
            with self.assertRaises(ValueError):
                self.qualify(self.baseline, review)
        changed_camera = encode(json.loads(self.camera) | {"cameraId": "other"})
        review = self.review | {"cameraConfigSha256": digest(changed_camera)}
        with self.assertRaises(ValueError):
            qualify(self.policy, *self.baseline, encode(review), self.now, camera_bytes=changed_camera)

    def test_selection_rejects_changed_config_camera_and_expired_revision(self):
        selected = encode(self.selected)
        for kwargs in ({"config_bytes": self.policy + b" "},
                       {"config_bytes": encode(json.loads(self.policy) | {"modelVersion": "v3"})},
                       {"camera_bytes": self.camera + b" "},
                       {"camera_bytes": encode(json.loads(self.camera) | {"maxDarkPercent": 40})}):
            with self.assertRaises(ValueError):
                selection(selected, self.now, **kwargs)
        for now in (self.now - dt.timedelta(seconds=1), self.now + dt.timedelta(seconds=1800)):
            with self.assertRaises(ValueError):
                selection(selected, now, config_bytes=self.policy)
        remote = self.qualify(self.baseline, camera=False)
        with self.assertRaises(ValueError):
            selection(encode(remote), self.now, camera_bytes=self.camera)

    def monitor(self, evidence, baseline=None):
        return monitor(encode(self.selected), self.policy, self.baseline[1] if baseline is None else baseline,
                       *evidence, self.now + dt.timedelta(seconds=60))

    def test_monitor_flags_degraded_accuracy_and_new_data(self):
        accepted = self.monitor(self.evidence("fresh", 30))
        self.assertEqual(accepted["status"], "within-thresholds")
        self.assertEqual(accepted["revision"], 2)
        declined = self.monitor(self.evidence("fresh", 30, good=False))
        self.assertEqual(declined["status"], "review-required")
        self.assertIn("minFailRecallBps", declined["failedRequirements"])
        self.assertIn("minCoverageBps", declined["failedRequirements"])

    def test_monitor_cannot_relax_criteria_reuse_baseline_or_older_reports(self):
        reused = self.evidence("baseline", 30)
        old = self.evidence("old", -30)
        weakened = self.evidence("weak", 30, thresholds={"minFailRecallBps": 9999})
        fixture = self.evidence("fixture", 30, source="fixture")
        for evidence in (reused, old, weakened, fixture):
            with self.assertRaises(ValueError):
                self.monitor(evidence)
        with self.assertRaises(ValueError):
            self.monitor(self.evidence("new", 30), self.baseline[1] + b" ")

    def test_cli_and_adapter_current_selection(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            paths = {}
            def save(name, data):
                path = root / name
                path.write_bytes(data)
                path.chmod(0o600)
                paths[name] = str(path)
            for name, data in zip(("config", "plan", "labels", "reports", "review", "camera"),
                                  (self.policy, *self.baseline, encode(self.review), self.camera)):
                save(name, data)
            args = [sys.executable, str(Path(__file__).with_name("vision_release.py")), "qualify"]
            for name, path in paths.items():
                args.extend(["--" + name, path])
            result = subprocess.run(args, capture_output=True, check=True)
            save("selection", result.stdout)
            selected = json.loads(result.stdout)
            # The qualification emitted just now; construct a report in that window.
            fresh = json.loads(self.baseline[2])[0] | {"occurredAt": selected["selectedAt"]}
            save("report", encode(fresh))
            adapter = [sys.executable, str(Path(__file__).with_name("vision_report.py")),
                       "--config", paths["config"], "--report", paths["report"], "--selection", paths["selection"]]
            report = json.loads(subprocess.run(adapter, capture_output=True, check=True).stdout)
            self.assertEqual(report["outcome"], "pass")
            self.assertIn("selection=" + digest((root / "selection").read_bytes()), report["summary"])
            self.assertIn("rev=2", report["summary"])
            self.assertLessEqual(len(report["summary"]), 500)
            save("report", encode(fresh | {"occurredAt": self.stamp(-60)}))
            self.assertNotEqual(subprocess.run(adapter, capture_output=True).returncode, 0)
            # A fixture evaluation cannot generate a selection file.
            for name, data in zip(("plan", "labels", "reports"), self.evidence("fixture", -30, source="fixture")):
                save(name, data)
            save("review", encode(self.review_for(self.evidence("fixture", -30, source="fixture"))))
            result = subprocess.run(args, capture_output=True)
            self.assertEqual((result.returncode, result.stdout), (1, b""))

    def test_camera_checks_selection_before_and_after_bounded_capture(self):
        # No V4L2 device is opened. A selection mismatch must prevent capture.
        expected = self.selected
        argv = ["camera_inspect", "--config", "/private/config", "--selection", "/private/selection"]
        with patch("sys.argv", argv), patch("camera_inspect.now_utc", return_value=self.now), \
                patch("camera_inspect.private_bytes", side_effect=[self.camera, encode(expected | {"cameraId": "other"})]), \
                patch("camera_inspect.capture") as capture:
            with self.assertRaises(ValueError):
                camera_inspect.main()
            capture.assert_not_called()
        with patch("sys.argv", argv), patch("camera_inspect.now_utc", return_value=self.now), \
                patch("camera_inspect.private_bytes", side_effect=[self.camera, encode(expected | {"validUntil": self.stamp(5)})]), \
                patch("camera_inspect.capture") as capture:
            with self.assertRaises(ValueError):
                camera_inspect.main()
            capture.assert_not_called()
        with patch("sys.argv", argv), patch("camera_inspect.now_utc", side_effect=[
                self.now, self.now, self.now, self.now + dt.timedelta(seconds=1800)]), \
                patch("camera_inspect.private_bytes", side_effect=[self.camera, encode(expected)]), \
                patch("camera_inspect.capture", return_value=bytes(camera_inspect.PIXELS)) as capture, \
                patch("builtins.print") as output:
            with self.assertRaises(ValueError):
                camera_inspect.main()
            capture.assert_called_once()
            output.assert_not_called()


if __name__ == "__main__":
    unittest.main()
