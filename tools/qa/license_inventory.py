"""Collect or verify third-party license notices from resolved Cargo packages."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import zipfile

NOTICE = re.compile(r"^(?:LICENSE|LICENCE|COPYING|COPYRIGHT|NOTICE|UNLICENSE)(?:[._-].*)?$", re.I)
COMPONENT = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_.+-]*")
MAX_FILE = 2 * 1024 * 1024
MAX_TOTAL = 64 * 1024 * 1024


def inventory(metadata, emit):
    report, total = [], 0
    labels = set()
    for p in sorted(metadata["packages"], key=lambda x: (x["name"], x["version"])):
        if not p.get("source"):
            continue
        root = Path(p["manifest_path"]).parent.resolve(strict=True)
        label = p["name"] + "-" + p["version"]
        if not all(COMPONENT.fullmatch(p[key]) for key in ("name", "version")) or label.casefold() in labels:
            raise ValueError("Unsafe or ambiguous Cargo package label")
        labels.add(label.casefold())
        # Only license/notice filenames and explicit package license_file.
        paths = {f for f in root.rglob("*") if NOTICE.fullmatch(f.name) and f.is_file() and not f.is_symlink()}
        declared = None
        if p.get("license_file"):
            path = root / p["license_file"]
            declared = path.resolve()
            if not declared.is_relative_to(root) or path.is_symlink() or not declared.is_file():
                raise ValueError("Declared Cargo license file is unavailable or unsafe")
            paths.add(declared)
        entries = []
        names = set()
        for path in sorted(paths):
            real = path.resolve()
            if not real.is_relative_to(root) or path.is_symlink() or not real.is_file():
                continue
            relative = real.relative_to(root).as_posix()
            if ("\\" in relative or ":" in relative or not relative.isprintable()
                    or relative.casefold() in names):
                raise ValueError("Unsafe notice path")
            names.add(relative.casefold())
            with real.open("rb") as notice:
                content = notice.read(MAX_FILE + 1)
            if not content:
                if real == declared:
                    raise ValueError("Declared Cargo license file is empty")
                continue
            if len(content) > MAX_FILE:
                raise ValueError("Notice file exceeds collection limit")
            total += len(content)
            if total > MAX_TOTAL:
                raise ValueError("Notice collection exceeds limit")
            emit(label + "/" + relative, content)
            entries.append({"file": relative, "sha256": hashlib.sha256(content).hexdigest()})
        report.append({"name": p["name"], "version": p["version"], "source": p["source"],
                       "licenseExpression": p.get("license"), "notices": entries})
    if not report:
        raise ValueError("No third-party Cargo packages found")
    emit("inventory.json", (json.dumps({
        "schemaVersion": 1, "packages": report, "licenseClearance": "not-established",
        "missingNoticeFiles": sum(not p["notices"] for p in report),
        "missingLicenseExpression": sum(not p["licenseExpression"] for p in report)
    }, indent=2) + "\n").encode())
    return len(report)


def collect(metadata, output):
    names = set()
    with Path(output).open("xb") as file:
        try:
            with zipfile.ZipFile(file, "w", compression=zipfile.ZIP_DEFLATED) as archive:
                def write(name, content):
                    if name in names:
                        raise ValueError("Duplicate notice entry")
                    names.add(name)
                    archive.writestr(name, content)
                return inventory(metadata, write)
        except Exception:
            file.close()
            Path(output).unlink(missing_ok=True)
            raise


def verify(metadata, bundle):
    # Compare to a fresh locked source tree. Never extract paths supplied by a bundle.
    with zipfile.ZipFile(bundle) as archive:
        remaining = set(archive.namelist())
        if len(remaining) != len(archive.infolist()):
            raise ValueError("Duplicate notice entry")

        def check(name, content):
            if name not in remaining:
                raise ValueError("Missing or repeated notice entry")
            info = archive.getinfo(name)
            if (info.compress_type not in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED)
                    or info.file_size != len(content) or archive.read(info) != content):
                raise ValueError("Notice bundle does not match resolved Cargo packages")
            remaining.remove(name)

        count = inventory(metadata, check)
        if remaining:
            raise ValueError("Unexpected notice entries")
        return count


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--metadata", required=True)
    mode = p.add_mutually_exclusive_group(required=True)
    mode.add_argument("--output")
    mode.add_argument("--verify", metavar="BUNDLE")
    a = p.parse_args()
    metadata = json.loads(Path(a.metadata).read_text())
    if a.verify:
        print("Third-party Cargo packages verified:", verify(metadata, a.verify))
    else:
        print("Third-party Cargo packages inventoried:", collect(metadata, a.output))


if __name__ == "__main__":
    main()
