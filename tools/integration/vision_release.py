"""Qualify and monitor an operator-selected model/camera revision offline.

Only the site's protected local selection file chooses a release. This tool
recalculates evidence; it neither deploys models nor operates equipment.
"""
import argparse
import hashlib
import json
import re
import sys

from camera_inspect import now_utc, utc_timestamp, validate as validate_camera
from mqtt_relay import private_bytes, strict_json
from vision_accuracy import RATES, SCOPE, evaluate, ground_truth
from vision_report import BINDING, POLICY

PINS = {"config", "plan", "labels", "reports"}
MINIMUMS = {"minSamplesPerClass", *RATES}
REVIEW_FIELDS = {"schemaVersion", "revision", "releaseReference", "approvalReference",
                 "validUntil", "inputSha256", "cameraConfigSha256"}
SELECTION_FIELDS = REVIEW_FIELDS | BINDING | {
    "sourceKind", "selectedAt", "datasetReference", "labelReviewReference", "minimums"
}


class NotEligible(ValueError):
    """Valid evidence that does not meet deployment qualification criteria."""


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def valid_digest(value):
    return isinstance(value, str) and bool(re.fullmatch("[a-f0-9]{64}", value))


def reference(value):
    return isinstance(value, str) and bool(re.fullmatch(r"[A-Za-z0-9_.:-]{1,120}", value))


def validate_review(review, now):
    if (type(review["schemaVersion"]) is not int or review["schemaVersion"] != 1
            or type(review["revision"]) is not int or not 1 <= review["revision"] <= 2**31 - 1
            or not all(reference(review[key]) for key in ("releaseReference", "approvalReference"))
            or not isinstance(review["inputSha256"], dict) or review["inputSha256"].keys() != PINS
            or not all(valid_digest(pin) for pin in review["inputSha256"].values())
            or not (review["cameraConfigSha256"] is None or valid_digest(review["cameraConfigSha256"]))
            or utc_timestamp(review["validUntil"]) <= now):
        raise ValueError("Invalid release review")


def validate_minimums(minimums):
    if (not isinstance(minimums, dict) or minimums.keys() != MINIMUMS
            or any(type(minimums[key]) is not int or not 1 <= minimums[key] <= 10000 for key in RATES)
            or type(minimums["minSamplesPerClass"]) is not int
            or not 1 <= minimums["minSamplesPerClass"] <= 5000):
        raise ValueError("Invalid release acceptance criteria")


def selection(selection_bytes, now, *, config_bytes=None, camera_bytes=None):
    """Check a trusted local manifest against the exact selected input bytes."""
    selected = strict_json(selection_bytes)
    if not isinstance(selected, dict) or selected.keys() != SELECTION_FIELDS:
        raise ValueError("Expected an exact vision selection manifest")
    validate_review(selected, now)
    validate_minimums(selected["minimums"])
    if (selected["sourceKind"] != "held-out" or utc_timestamp(selected["selectedAt"]) > now
            or not all(reference(selected[key]) for key in ("datasetReference", "labelReviewReference"))
            or not valid_digest(selected["modelSha256"])):
        raise ValueError("Selection is not current and held-out")
    if config_bytes is not None:
        config = strict_json(config_bytes)
        if (digest(config_bytes) != selected["inputSha256"]["config"]
                or not isinstance(config, dict) or config.keys() != POLICY
                or any(config[key] != selected[key] for key in BINDING)
                or not utc_timestamp(config["approvedFrom"]) <= utc_timestamp(selected["selectedAt"])
                or utc_timestamp(selected["validUntil"]) > utc_timestamp(config["consentUntil"])):
            raise ValueError("Provider approval differs from active selection")
    if camera_bytes is not None:
        camera = validate_camera(strict_json(camera_bytes), now)
        if (digest(camera_bytes) != selected["cameraConfigSha256"]
                or any(camera[key] != selected[key] for key in SCOPE)
                or utc_timestamp(selected["validUntil"]) > utc_timestamp(camera["consentUntil"])):
            raise ValueError("Local camera differs from active selection")
    return selected


def qualify(config_bytes, plan_bytes, label_bytes, report_bytes, review_bytes, now, *, camera_bytes=None):
    review = strict_json(review_bytes)
    if not isinstance(review, dict) or review.keys() != REVIEW_FIELDS:
        raise ValueError("Expected a release review")
    validate_review(review, now)
    expected = {"config": digest(config_bytes), "plan": digest(plan_bytes),
                "labels": digest(label_bytes), "reports": digest(report_bytes)}
    if expected != review["inputSha256"]:
        raise ValueError("Reviewed evidence has changed")
    if (None if camera_bytes is None else digest(camera_bytes)) != review["cameraConfigSha256"]:
        raise ValueError("Reviewed local camera configuration has changed")
    result = evaluate(config_bytes, plan_bytes, label_bytes, report_bytes, now)
    if result["sourceKind"] != "held-out" or not result["thresholdsMet"]:
        raise NotEligible("Selection requires a successful held-out evaluation")
    policy, plan, labels = map(strict_json, (config_bytes, plan_bytes, label_bytes))
    selected = review | {key: policy[key] for key in BINDING} | {
        "sourceKind": result["sourceKind"],
        "selectedAt": now.isoformat(timespec="microseconds").replace("+00:00", "Z"),
        "datasetReference": labels["datasetReference"],
        "labelReviewReference": labels["reviewReference"],
        "minimums": {key: plan[key] for key in sorted(MINIMUMS)}
    }
    selection(json.dumps(selected).encode(), now, config_bytes=config_bytes, camera_bytes=camera_bytes)
    return selected


def monitor(selection_bytes, config_bytes, baseline_label_bytes, plan_bytes, label_bytes, report_bytes, now):
    selected = selection(selection_bytes, now, config_bytes=config_bytes)
    if digest(baseline_label_bytes) != selected["inputSha256"]["labels"]:
        raise ValueError("Expected the qualified release baseline labels")
    result = evaluate(config_bytes, plan_bytes, label_bytes, report_bytes, now)
    plan, labels, baseline, reports = map(strict_json, (plan_bytes, label_bytes, baseline_label_bytes, report_bytes))
    baseline_frames = ground_truth(strict_json(config_bytes), {"sourceKind": "held-out"}, baseline)
    if (result["sourceKind"] != "held-out"
            or labels["datasetReference"] == selected["datasetReference"]
            or set(labels["labels"]).intersection(baseline_frames)
            or any(plan[key] < selected["minimums"][key] for key in MINIMUMS)
            or any(utc_timestamp(report["occurredAt"]) < utc_timestamp(selected["selectedAt"]) for report in reports)):
        raise ValueError("Expected fresh held-out observations and original or stricter criteria")
    return result | {"releaseReference": selected["releaseReference"], "revision": selected["revision"],
                     "status": "within-thresholds" if result["thresholdsMet"] else "review-required"}


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    commands = parser.add_subparsers(dest="command", required=True)
    for command in ("qualify", "monitor"):
        sub = commands.add_parser(command, allow_abbrev=False)
        for flag in ("config", "plan", "labels", "reports"):
            sub.add_argument("--" + flag, required=True)
        if command == "qualify":
            sub.add_argument("--review", required=True)
            sub.add_argument("--camera")
        else:
            sub.add_argument("--selection", required=True)
            sub.add_argument("--baseline-labels", required=True)
    args = parser.parse_args()
    try:
        config, plan = (private_bytes(path, 8192) for path in (args.config, args.plan))
        labels = private_bytes(args.labels, 2 * 1024 * 1024)
        reports = private_bytes(args.reports, 16 * 1024 * 1024)
        if args.command == "qualify":
            camera = private_bytes(args.camera, 8192) if args.camera else None
            result = qualify(config, plan, labels, reports, private_bytes(args.review, 8192), now_utc(),
                             camera_bytes=camera)
        else:
            result = monitor(private_bytes(args.selection, 8192), config,
                             private_bytes(args.baseline_labels, 2 * 1024 * 1024),
                             plan, labels, reports, now_utc())
    except NotEligible:
        print("Selection withheld. Successful held-out evaluation required.", file=sys.stderr)
        return 1
    except (OSError, ValueError, RecursionError):
        print("Vision release rejected. Check private evidence, approvals and selection.", file=sys.stderr)
        return 2
    print(json.dumps(result, separators=(",", ":"), sort_keys=True))
    return 1 if result.get("status") == "review-required" else 0


if __name__ == "__main__":
    sys.exit(main())
