"""Compare an approved provider's inspection decisions with independently reviewed labels.

This offline calculation never reads images, runs inference or authorizes an
equipment action. Each decision must satisfy the original provider contract.
"""
import argparse
import hashlib
import json
import re
import sys

from camera_inspect import now_utc
from mqtt_relay import private_bytes, strict_json
from vision_report import POLICY, validate_report

CLASSES = ("pass", "fail")
SCOPE = {"projectId", "profileRevision", "cameraId", "consentReference"}
MAX_SAMPLES = 10_000
RATES = ("minAccuracyBps", "minCoverageBps", "minPassRecallBps", "minFailRecallBps")


def validate_plan(plan, pins):
    fields = {"schemaVersion", "sourceKind", "configSha256", "labelsSha256", "minSamplesPerClass", *RATES}
    if (not isinstance(plan, dict) or plan.keys() != fields
            or type(plan["schemaVersion"]) is not int or plan["schemaVersion"] != 1
            or plan["sourceKind"] not in ("fixture", "held-out")
            or plan["configSha256"] != pins["config"] or plan["labelsSha256"] != pins["labels"]):
        raise ValueError("Expected a matching evaluation plan")
    minimum = plan["minSamplesPerClass"]
    if (type(minimum) is not int or not 1 <= minimum <= MAX_SAMPLES // 2
            or any(type(plan[key]) is not int or not 1 <= plan[key] <= 10_000 for key in RATES)):
        raise ValueError("Invalid sample requirement or basis points")


def ground_truth(config, plan, document):
    fields = SCOPE | {"schemaVersion", "sourceKind", "datasetReference", "reviewReference", "labels"}
    if (not isinstance(document, dict) or document.keys() != fields
            or type(document["schemaVersion"]) is not int or document["schemaVersion"] != 1
            or document["sourceKind"] != plan["sourceKind"]
            or any(document[key] != config[key] for key in SCOPE)):
        raise ValueError("Expected reviewed labels in the planned scope")
    for key in ("datasetReference", "reviewReference"):
        if not isinstance(document[key], str) or not re.fullmatch(r"[A-Za-z0-9_.:-]{1,120}", document[key]):
            raise ValueError("Expected a bounded review or dataset reference")
    labels = document["labels"]
    if (not isinstance(labels, dict) or not 2 <= len(labels) <= MAX_SAMPLES
            or any(not re.fullmatch("[a-f0-9]{64}", frame) or label not in CLASSES
                   for frame, label in labels.items())
            or set(labels.values()) != set(CLASSES)):
        raise ValueError("Expected reviewed frames with both classes represented")
    return labels


def confusion_matrix(config, labels, reports, now):
    if not isinstance(reports, list) or len(reports) != len(labels):
        raise ValueError("One report required per reviewed frame")
    matrix = {label: dict.fromkeys((*CLASSES, "blocked"), 0) for label in CLASSES}
    remaining = labels.copy()
    seen = set()
    for report in reports:
        validate_report(config, report, now)
        expected = remaining.pop(report["frameSha256"], None)
        if expected is None or report["externalResultId"] in seen:
            raise ValueError("Unmatched frame or reused result")
        seen.add(report["externalResultId"])
        matrix[expected][report["outcome"]] += 1
    return matrix


def score(matrix, plan):
    per_class = {}
    for label, row in matrix.items():
        support = sum(row.values())
        predicted = sum(other[label] for other in matrix.values())
        correct = row[label]
        per_class[label] = {
            "support": support, "predicted": predicted,
            "precision": correct / predicted if predicted else None,
            "recall": correct / support, "f1": 2 * correct / (support + predicted)
        }

    total = sum(item["support"] for item in per_class.values())
    decided = sum(item["predicted"] for item in per_class.values())
    correct = sum(matrix[label][label] for label in CLASSES)
    # Keep abstentions in every truth denominator. Compare unrounded counts.
    rates = {
        "minAccuracyBps": (correct, total), "minCoverageBps": (decided, total),
        "minPassRecallBps": (matrix["pass"]["pass"], per_class["pass"]["support"]),
        "minFailRecallBps": (matrix["fail"]["fail"], per_class["fail"]["support"])
    }
    failed = [name for name, (n, d) in rates.items() if n * 10_000 < plan[name] * d]
    if any(item["support"] < plan["minSamplesPerClass"] for item in per_class.values()):
        failed.append("minSamplesPerClass")
    return {"sampleCount": total, "confusionMatrix": matrix, "perClass": per_class,
            "accuracy": correct / total, "coverage": decided / total,
            "thresholdsMet": not failed, "failedRequirements": failed}


def evaluate(config_bytes, plan_bytes, label_bytes, report_bytes, now):
    files = {"config": config_bytes, "plan": plan_bytes, "labels": label_bytes, "reports": report_bytes}
    pins = {name: hashlib.sha256(data).hexdigest() for name, data in files.items()}
    plan = strict_json(plan_bytes)
    validate_plan(plan, pins)
    config = strict_json(config_bytes)
    if not isinstance(config, dict) or config.keys() != POLICY:
        raise ValueError("Expected a provider approval")
    labels = ground_truth(config, plan, strict_json(label_bytes))
    matrix = confusion_matrix(config, labels, strict_json(report_bytes), now)
    return {"schemaVersion": 1, "sourceKind": plan["sourceKind"], "modelSha256": config["modelSha256"],
            "inputSha256": pins, **score(matrix, plan)}


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--config", required=True, help="Private provider approval JSON")
    parser.add_argument("--plan", required=True, help="Private frozen evaluation plan JSON")
    parser.add_argument("--labels", required=True, help="Private reviewed reference labels JSON")
    parser.add_argument("--reports", required=True, help="Private array of provider reports")
    args = parser.parse_args()
    try:
        result = evaluate(private_bytes(args.config, 8192), private_bytes(args.plan, 8192),
                          private_bytes(args.labels, 2 * 1024 * 1024),
                          private_bytes(args.reports, 16 * 1024 * 1024), now_utc())
    except (OSError, ValueError, RecursionError):
        print("Evaluation rejected. Check private files, plan, approval and frame alignment.", file=sys.stderr)
        return 2
    print(json.dumps(result, separators=(",", ":")))
    return 0 if result["thresholdsMet"] else 1


if __name__ == "__main__":
    sys.exit(main())
