"""Collect third-party license metadata and original notice bytes from resolved Cargo packages."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import zipfile

NOTICE = re.compile(r"^(?:LICENSE|LICENCE|COPYING|COPYRIGHT|NOTICE|UNLICENSE)(?:[._-].*)?$", re.I)
MAX_FILE = 2 * 1024 * 1024
MAX_TOTAL = 64 * 1024 * 1024


def collect(metadata, output):
    report, total = [], 0
    with zipfile.ZipFile(output, "x", compression=zipfile.ZIP_DEFLATED) as archive:
        for p in sorted(metadata["packages"], key=lambda x: (x["name"], x["version"])):
            if not p.get("source"):
                continue
            root = Path(p["manifest_path"]).parent.resolve()
            label = p["name"] + "-" + p["version"]
            # Only license/notice filenames and explicit package license_file.
            paths = {f for f in root.rglob("*") if NOTICE.fullmatch(f.name) and f.is_file() and not f.is_symlink()}
            if p.get("license_file"):
                paths.add(root / p["license_file"])
            entries = []
            for path in sorted(paths):
                real = path.resolve()
                if not real.is_relative_to(root) or path.is_symlink() or not real.is_file():
                    continue
                if real.stat().st_size == 0:
                    continue
                if real.stat().st_size > MAX_FILE:
                    raise ValueError("Notice file exceeds collection limit")
                content = real.read_bytes()
                total += len(content)
                if total > MAX_TOTAL:
                    raise ValueError("Notice collection exceeds limit")
                relative = real.relative_to(root).as_posix()
                entry = label + "/" + relative
                archive.writestr(entry, content)
                entries.append({"file": relative, "sha256": hashlib.sha256(content).hexdigest()})
            report.append({"name": p["name"], "version": p["version"], "source": p["source"],
                           "licenseExpression": p.get("license"), "notices": entries})
        archive.writestr("inventory.json", json.dumps({
            "schemaVersion": 1, "packages": report, "licenseClearance": "not-established",
            "missingNoticeFiles": sum(not p["notices"] for p in report),
            "missingLicenseExpression": sum(not p["licenseExpression"] for p in report)
        }, indent=2) + "\n")
    return len(report)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--metadata", required=True)
    p.add_argument("--output", required=True)
    a = p.parse_args()
    print("Third-party Cargo packages inventoried:", collect(json.loads(Path(a.metadata).read_text()), a.output))


if __name__ == "__main__":
    main()
