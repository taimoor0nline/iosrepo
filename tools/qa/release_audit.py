"""Fail-closed dependency scan gate for the existing release evidence artifacts.

A clear scan is only one prerequisite; it is not security or license approval.
"""
import argparse
import hashlib
import io
import json
import re
from pathlib import Path
import sys
import zipfile
import zlib

MAX_FILE = 16 * 1024 * 1024


def member(archive, name):
    matching = [info for info in archive.infolist() if info.filename == name]
    if len(matching) != 1 or matching[0].file_size > MAX_FILE or matching[0].is_dir():
        raise ValueError("Missing, ambiguous or excessive evidence member")
    return archive.read(matching[0])


def unique_fields(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate evidence property")
        result[key] = value
    return result


def reject_constant(_):
    raise ValueError("Invalid JSON number")


def document(archive, name):
    result = json.loads(member(archive, name), object_pairs_hook=unique_fields, parse_constant=reject_constant)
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


def nonempty(value):
    return isinstance(value, str) and bool(value.strip())


def result(code, findings, warnings=0):
    # Nonzero exit or warnings are not cleared automatically, even if the
    # audit's configured severity threshold did not make the scan fail.
    return {"exitCode": code, "findings": findings, "warnings": warnings,
            "state": "clear-scan-only" if code == findings == warnings == 0 else "blocked"}


def rust_scan(archive, scope):
    scan = document(archive, scope + ".json")
    code = exit_status(archive, scope + ".exit")
    if member(archive, scope + ".stderr").strip() or scan.get("error") or scan.get("errors"):
        raise ValueError("Review Rust audit diagnostic output")
    if count(scan["database"]["advisory-count"]) == 0 or count(scan["lockfile"]["dependency-count"]) == 0:
        raise ValueError("Rust advisory database or lockfile empty")
    settings = scan["settings"]
    warnings = settings["informational_warnings"]
    if (any(settings[k] != [] for k in ("ignore", "target_arch", "target_os"))
            or settings["severity"] is not None or not isinstance(warnings, list)
            or sorted(warnings) != ["notice", "unmaintained", "unsound"]):
        raise ValueError("Rust audit excluded advisories or targets")
    vulnerable = scan["vulnerabilities"]
    findings = count(vulnerable["count"])
    if not isinstance(vulnerable["list"], list) or findings != len(vulnerable["list"]) or vulnerable["found"] is not (findings > 0):
        raise ValueError("Rust audit count mismatch")
    warnings = scan["warnings"]
    if not isinstance(warnings, dict) or any(not isinstance(v, list) for v in warnings.values()):
        raise ValueError("Invalid Rust warning evidence")
    return result(code, findings, sum(map(len, warnings.values())))


def npm_inventory_size(inventory):
    dependencies = inventory.get("dependencies")
    if not dependencies or inventory.get("problems") or inventory.get("error"):
        raise ValueError("Missing npm inventory")
    resolved = set()
    pending = [dependencies]
    while pending:
        group = pending.pop()
        if not isinstance(group, dict):
            raise ValueError("Invalid npm dependency group")
        for name, data in group.items():
            if not nonempty(name) or not isinstance(data, dict):
                raise ValueError("Invalid npm dependency")
            # npm ls --all emits empty nested entries for unsupported optional platforms.
            if not data and group is not dependencies:
                continue
            if (not nonempty(data.get("version")) or any(data.get(k) for k in
                    ("missing", "invalid", "extraneous", "problems", "error"))):
                raise ValueError("Incomplete npm dependency")
            resolved.add((name, data["version"]))
            if "dependencies" in data:
                pending.append(data["dependencies"])
    return len(resolved)


def npm_scan(archive):
    scan = document(archive, "npm-vulnerabilities.json")
    package_count = npm_inventory_size(document(archive, "npm.json"))
    code = exit_status(archive, "npm-audit.exit")
    if member(archive, "npm-vulnerabilities.stderr").strip() or scan.get("error") or count(scan["auditReportVersion"]) != 2:
        raise ValueError("npm scan unavailable or uncertain")
    counts = scan["metadata"]["vulnerabilities"]
    findings = count(counts["total"])
    if sum(count(counts[k]) for k in ("info", "low", "moderate", "high", "critical")) != findings:
        raise ValueError("npm counts inconsistent")
    if (not isinstance(scan["vulnerabilities"], dict) or len(scan["vulnerabilities"]) != findings
            or count(scan["metadata"]["dependencies"]["total"]) < package_count):
        raise ValueError("npm findings or dependency count inconsistent")
    return result(code, findings)


def nuget_frameworks(frames):
    if not isinstance(frames, list):
        raise ValueError("Invalid NuGet frameworks")
    names = set()
    for frame in frames:
        name = frame.get("framework")
        if not nonempty(name) or name in names or frame.get("error") or frame.get("problems"):
            raise ValueError("Incomplete or duplicate NuGet framework evidence")
        names.add(name)
    return names


def nuget_scan(archive):
    scan = document(archive, "nuget-vulnerabilities.json")
    inventory = document(archive, "nuget.json")
    code = exit_status(archive, "nuget-audit.exit")
    if (member(archive, "nuget-vulnerabilities.stderr").strip()
            or any(count(report["version"]) != 1 or report.get("problems") or report.get("error")
                   for report in (scan, inventory))):
        raise ValueError("NuGet scan unavailable or uncertain")
    # Match the workflow's complete reports. Filtered inventories such as
    # --outdated also carry --include-transitive but omit current packages.
    if (sorted(scan["parameters"].split()) != ["--include-transitive", "--vulnerable"]
            or inventory["parameters"].split() != ["--include-transitive"]
            or not isinstance(scan["sources"], list) or not scan["sources"]
            or not all(map(nonempty, scan["sources"]))):
        raise ValueError("Expected unfiltered NuGet inventory, transitive vulnerability scan and sources")
    projects = scan["projects"]
    inventoried = inventory["projects"]
    if (any(not isinstance(group, list) or len(group) != 1 or group[0].get("problems")
            or group[0].get("error") for group in (projects, inventoried))
            or projects[0]["path"] != inventoried[0]["path"]
            or not projects[0]["path"].replace("\\", "/").endswith("/src/Robotics.Api/Robotics.Api.csproj")):
        raise ValueError("NuGet project evidence mismatch")
    frameworks = inventoried[0]["frameworks"]
    targets = nuget_frameworks(frameworks)
    if not any(frame.get("topLevelPackages") for frame in frameworks):
        raise ValueError("NuGet inventory has no package entries")
    for frame in frameworks:
        for key in ("topLevelPackages", "transitivePackages"):
            packages = frame.get(key, [])
            if not isinstance(packages, list) or any(not nonempty(p.get("id")) or not nonempty(p.get("resolvedVersion"))
                                                    for p in packages):
                raise ValueError("NuGet inventory has unresolved packages")
    findings = 0
    # dotnet omits frameworks for a clean vulnerability scan. Present sections
    # must match the scanner's array format, even when empty.
    scanned = projects[0].get("frameworks", [])
    if not nuget_frameworks(scanned) <= targets:
        raise ValueError("NuGet scan references a framework outside the inventory")
    for frame in scanned:
        for key in ("topLevelPackages", "transitivePackages"):
            packages = frame.get(key, [])
            if not isinstance(packages, list):
                raise ValueError("Invalid NuGet package scan")
            for package in packages:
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
            # Hash and scan the same bounded snapshot, even if the path is replaced.
            with path.open("rb") as source:
                bundle = source.read(MAX_FILE + 1)
            if len(bundle) > MAX_FILE:
                raise ValueError("Archive exceeds limit")
            hashes[name] = hashlib.sha256(bundle).hexdigest()
            with zipfile.ZipFile(io.BytesIO(bundle)) as archive:
                if len(archive.infolist()) > 64 or any(info.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED)
                                                       for info in archive.infolist()):
                    raise ValueError("Unsupported dependency archive")
                stamp = document(archive, "candidate.json")
                if count(stamp["schemaVersion"]) != 1 or stamp != {
                        "schemaVersion": 1, **candidate, "scope": name}:
                    raise ValueError("Evidence is not from the requested candidate run and scope")
                for key, scan in scans.items():
                    checks[key] = scan(archive)
        except (ValueError, TypeError, KeyError, IndexError, AttributeError, OSError, RuntimeError, EOFError, zlib.error, zipfile.BadZipFile):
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
