#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
target=thumbv6m-none-eabi
manifest=native/embedded-fixture/Cargo.toml
out="${1:?Specify a new output directory}"
[[ ! -e "$out" ]] || { echo "Output already exists" >&2; exit 2; }
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cargo test --locked --manifest-path "$manifest" --target-dir "$tmp/host"
artifact=libaxonforge_embedded_fixture.rlib
for n in first second; do
  rm -rf "$tmp/cross"
  cargo build --locked --release --target "$target" --manifest-path "$manifest" --target-dir "$tmp/cross"
  cp "$tmp/cross/$target/release/$artifact" "$tmp/$n.rlib"
done
first="$tmp/first.rlib"
second="$tmp/second.rlib"
cmp "$first" "$second"
mkdir -p "$out"
cp -- "$first" "$out/$artifact"
python3 - "$out" "$artifact" "$target" <<'PY'
import hashlib, json, pathlib, subprocess, sys
out = pathlib.Path(sys.argv[1])
artifact = out / sys.argv[2]
digest = hashlib.sha256(artifact.read_bytes()).hexdigest()
manifest = {
    "schemaVersion": 1,
    "artifactKind": "non-flashable-rust-library",
    "candidateBoardFamily": "rp2040",
    "target": sys.argv[3],
    "sourceCommit": subprocess.check_output(["git","rev-parse","HEAD"], text=True).strip(),
    "toolchain": subprocess.check_output(["rustc","--version"], text=True).strip(),
    "artifactFileName": artifact.name,
    "artifactBytes": artifact.stat().st_size,
    "artifactSha256": digest,
    "hostTestsPassed": True,
    "twoLocalBuildsByteIdentical": True,
    "physicalAcceptance": "not-established"
}
(out / "build-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
(out / "SHA256SUMS").write_text(f"{digest}  {artifact.name}\n")
print(json.dumps(manifest, indent=2))
PY
(cd "$out" && sha256sum -c SHA256SUMS)
