"""Fail-closed dependency scan gate for the existing release evidence artifacts.

A clear scan is only one prerequisite; it is not security or license approval.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path
import sys
import zipfile

MAX_FILE = 16 * 1024 * 1024


def member(archive, name):
    matching = [info for info in archive.infolist() if info.filename == name]
    if len(matching) != 1 or matching[0].file_size > MAX_FILE or matching[0].is_dir():
        raise ValueError("Missing, ambiguous or excessive evidence member")
    return archive.read(matching[0])


def document(archive, name):
    result = json.loads(member(archive, name))
    if not isinstance(result, dict):
        raise ValueError("Invalid evidence object")
    return result


def exit_status(archive, name):
    value = member(archive, name).strip()
    if value not in (b"0", b"1"):
        raise ValueError("Scan did not report a recognized success/finding exit status")
    return int(value)


def count(value):
    if type(value) is not int or value < 0:
        raise ValueError("Invalid reported finding count")
    return value


def result(code, findings, warnings=0):
    # Nonzero exit or warnings are not cleared automatically, even if the
    # audit's configured severity threshold did not make the scan fail.
    return {"exitCode": code, "findings": findings, "warnings": warnings,
            "state": "clear-scan-only" if code == findings == warnings == 0 else "blocked"}


def rust_scan(archive, scope):
    scan = document(archive, scope + ".json")
    code = exit_status(archive, scope + ".exit")
    if member(archive, scope + ".stderr").strip():
        raise ValueError("Review Rust audit diagnostic output")
    if count(scan["database"]["advisory-count"]) == 0 or count(scan["lockfile"]["dependency-count"]) == 0:
        raise ValueError("Rust advisory database or lockfile empty")
    settings = scan["settings"]
    if any(settings[k] != [] for k in ("ignore", "target_arch", "target_os")) or settings["severity"] is not None or set(settings["informational_warnings"]) != {"unmaintained", "unsound", "notice"}:
        raise ValueError("Rust audit excluded advisories or targets")
    vulnerable = scan["vulnerabilities"]
    findings = count(vulnerable["count"])
    if not isinstance(vulnerable["list"], list) or findings != len(vulnerable["list"]) or vulnerable["found"] is not (findings > 0):
        raise ValueError("Rust audit count mismatch")
    warnings = scan["warnings"]
    if not isinstance(warnings, dict) or any(not isinstance(v, list) for v in warnings.values()):
        raise ValueError("Invalid Rust warning evidence")
    return result(code, findings, sum(map(len, warnings.values())))


def npm_scan(archive):
    scan = document(archive, "npm-vulnerabilities.json")
    code = exit_status(archive, "npm-audit.exit")
    if member(archive, "npm-vulnerabilities.stderr").strip() or scan.get("error") or scan["auditReportVersion"] != 2:
        raise ValueError("npm scan unavailable or uncertain")
    counts = scan["metadata"]["vulnerabilities"]
    findings = count(counts["total"])
    if sum(count(counts[k]) for k in ("info", "low", "moderate", "high", "critical")) != findings:
        raise ValueError("npm counts inconsistent")
    if not isinstance(scan["vulnerabilities"], dict) or len(scan["vulnerabilities"]) != findings or count(scan["metadata"]["dependencies"]["total"]) == 0:
        raise ValueError("npm findings or dependency count inconsistent")
    return result(code, findings)


def nuget_scan(archive):
    scan = document(archive, "nuget-vulnerabilities.json")
    inventory = document(archive, "nuget.json")
    code = exit_status(archive, "nuget-audit.exit")
    if member(archive, "nuget-vulnerabilities.stderr").strip() or scan["version"] != 1 or inventory["version"] != 1:
        raise ValueError("NuGet scan unavailable or uncertain")
    if not {"--vulnerable", "--include-transitive"} <= set(scan["parameters"].split()) or not scan["sources"]:
        raise ValueError("NuGet scan did not include transitive packages and sources")
    projects = scan["projects"]
    inventoried = inventory["projects"]
    if len(projects) != 1 or len(inventoried) != 1 or projects[0]["path"] != inventoried[0]["path"] or not projects[0]["path"].replace("\\", "/").endswith("/src/Robotics.Api/Robotics.Api.csproj"):
        raise ValueError("NuGet project evidence mismatch")
    if not any(frame.get("topLevelPackages") for frame in inventoried[0]["frameworks"]):
        raise ValueError("NuGet inventory has no package entries")
    findings = 0
    for frame in projects[0].get("frameworks", []):
        for key in ("topLevelPackages", "transitivePackages"):
            for package in frame.get(key, []):
                vulnerabilities = package["vulnerabilities"]
                if not isinstance(vulnerabilities, list) or not vulnerabilities:
                    raise ValueError("Incomplete NuGet vulnerability entry")
                findings += len(vulnerabilities)
    return result(code, findings)


def candidate_identity(repository, commit, run_id, attempt):
    if (not isinstance(repository, str) or not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository)
            or not isinstance(commit, str) or not re.fullmatch(r"[a-f0-9]{40}", commit)
            or not isinstance(run_id, str) or not re.fullmatch(r"[1-9][0-9]{0,19}", run_id)
            or not isinstance(attempt, str) or not re.fullmatch(r"[1-9][0-9]{0,5}", attempt)):
        raise ValueError("Invalid candidate identity")
    return {"repository": repository, "commit": commit, "workflowRunId": run_id, "runAttempt": attempt}


def inspect(rust_path, npm_path, nuget_path, candidate):
    candidate = candidate_identity(candidate["repository"], candidate["commit"],
                                   candidate["workflowRunId"], candidate["runAttempt"])
    checks = {}
    hashes = {}
    for name, path, scans in (
        ("rust", rust_path, {"rustEngine": lambda archive: rust_scan(archive, "engine"), "rustDesktop": lambda archive: rust_scan(archive, "desktop")}),
        ("npm", npm_path, {"npm": npm_scan}), ("nuget", nuget_path, {"nuget": nuget_scan})):
        try:
            path = Path(path)
            if path.stat().st_size > MAX_FILE:
                raise ValueError("Archive exceeds limit")
            hashes[name] = hashlib.sha256(path.read_bytes()).hexdigest()
            with zipfile.ZipFile(path) as archive:
                if document(archive, "candidate.json") != {
                        "schemaVersion": 1, **candidate, "scope": name}:
                    raise ValueError("Evidence is not from the requested candidate run and scope")
                for key, scan in scans.items():
                    checks[key] = scan(archive)
        except (ValueError, TypeError, KeyError, IndexError, AttributeError, OSError, RuntimeError, zipfile.BadZipFile):
            for key in scans:
                checks.setdefault(key, {"state": "missing-invalid-or-incomplete"})
    clear = all(check["state"] == "clear-scan-only" for check in checks.values())
    return {"schemaVersion": 2, "candidate": candidate, "archiveSha256": hashes, "checks": checks,
            "dependencyScanGate": "clear-scan-only" if clear else "blocked",
            "securityApproval": "not-established", "licenseApproval": "not-established",
            "productionRelease": "not-authorized-by-this-report"}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for kind in ("rust", "npm", "nuget"):
        parser.add_argument("--" + kind, required=True, help=kind + " dependency evidence ZIP from the same candidate workflow")
    parser.add_argument("--repository", required=True, help="Trusted workflow repository owner/name")
    parser.add_argument("--commit", required=True, help="Exact checked-out candidate commit")
    parser.add_argument("--run-id", required=True, help="Trusted GitHub Actions workflow run ID")
    parser.add_argument("--run-attempt", required=True, help="Workflow attempt; mixed attempts are rejected")
    args = parser.parse_args()
    try:
        candidate = candidate_identity(args.repository, args.commit, args.run_id, args.run_attempt)
    except ValueError as error:
        parser.error(str(error))
    report = inspect(args.rust, args.npm, args.nuget, candidate)
    print(json.dumps(report, indent=2))
    return 0 if report["dependencyScanGate"] == "clear-scan-only" else 1


if __name__ == "__main__":
    sys.exit(main())
