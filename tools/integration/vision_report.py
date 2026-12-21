"""Convert a site-approved provider's private vision result to a v1 inspection manifest.

The external provider owns image acquisition and inference. This adapter reads
metadata only. Matching provider declarations cannot establish image authenticity.
"""
import argparse
import datetime as dt
import hashlib
import json
import re
import sys
import uuid

from camera_inspect import now_utc, utc_timestamp
from mqtt_relay import private_bytes, strict_json

LABELS = {"providerId", "modelId", "modelVersion", "cameraId", "consentReference"}
BINDING = LABELS | {"projectId", "profileRevision", "modelSha256"}
POLICY = BINDING | {"approvedFrom", "consentUntil"}
RESULT = BINDING | {"occurredAt", "externalResultId", "findingReference", "frameSha256", "outcome"}


def validate_report(policy, result, now):
    if not isinstance(policy, dict) or policy.keys() != POLICY or not isinstance(result, dict) or result.keys() != RESULT:
        raise ValueError("Use one exact approval and provider report")
    if any(not isinstance(policy[key], str) or result[key] != policy[key] for key in BINDING):
        raise ValueError("Report outside approved project, camera or model")
    for key in ("projectId", "profileRevision"):
        identifier = uuid.UUID(policy[key])
        if not identifier.int or str(identifier) != policy[key]:
            raise ValueError("Invalid project or profile revision")
    for key in LABELS | {"findingReference", "externalResultId"}:
        limit = 120 if key == "externalResultId" else 32
        if not isinstance(result[key], str) or not 1 <= len(result[key]) <= limit or not re.fullmatch(r"[A-Za-z0-9_.:-]+", result[key]):
            raise ValueError("Expected a bounded external reference")
    for key in ("modelSha256", "frameSha256"):
        if not isinstance(result[key], str) or not re.fullmatch("[a-f0-9]{64}", result[key]):
            raise ValueError("Expected a provider-reported SHA-256 digest")
    start = utc_timestamp(policy["approvedFrom"])
    end = utc_timestamp(policy["consentUntil"])
    occurred = utc_timestamp(result["occurredAt"])
    if not start <= occurred <= now < end or end - start > dt.timedelta(days=30):
        raise ValueError("Report and conversion must be inside the same approved window")
    if result["outcome"] not in ("pass", "fail", "blocked"):
        raise ValueError("Invalid reported outcome")


def convert(policy, result, now):
    validate_report(policy, result, now)
    # Same provider result always maps to the same engineering code within this
    # project, including retries where a provider changed the reported outcome.
    identity = [result[key] for key in ("projectId", "profileRevision", "providerId", "externalResultId")]
    code = hashlib.sha256(json.dumps(identity, separators=(",", ":")).encode()).hexdigest()
    summary = (
        f"External vision report. Provider={result['providerId']}, camera={result['cameraId']}, "
        f"consent={result['consentReference']}, model={result['modelId']}@{result['modelVersion']}, "
        f"model-sha256={result['modelSha256']}, frame-sha256={result['frameSha256']}, "
        f"finding={result['findingReference']}. Independent review required."
    )
    return {
        "schemaVersion": 1, "resultKind": "inspection", "name": "External vision inspection",
        "projectId": result["projectId"], "profileRevision": result["profileRevision"],
        "code": "vision-" + code[:56], "externalResultId": result["externalResultId"],
        "summary": summary, "outcome": result["outcome"], "occurredAt": result["occurredAt"]
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", required=True, help="Private site approval JSON")
    parser.add_argument("--report", required=True, help="Private provider report JSON")
    args = parser.parse_args()
    try:
        policy = strict_json(private_bytes(args.config, 8192))
        result = strict_json(private_bytes(args.report, 8192))
        print(json.dumps(convert(policy, result, now_utc()), separators=(",", ":")))
    except (OSError, ValueError, RecursionError):
        print("Vision report rejected. Check approvals, scope and provider fields.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
