#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${1:?Usage: bash deploy/backup.sh /absolute/private/backup-dir}"
here=$(dirname "$0")
source "$here/backup-integrity.sh"
dest=${1%/}
private_directory "$dest" || { echo "Provide an absolute private directory owned by the caller" >&2; exit 2; }
compose=(docker compose -f "$here/compose.yaml")
stamp=$(date -u +%Y%m%dT%H%M%SZ)
out="$dest/axonforge-$stamp.dump"
tmp=$(mktemp -d "$dest/.axonforge-$stamp.XXXXXX")
trap 'rm -f -- "$tmp/archive" "$tmp/digest" "$tmp/manifest"; rmdir -- "$tmp"' EXIT
python3 "$here/recovery_manifest.py" backup "$tmp/archive" "$tmp/manifest"
test -s "$tmp/archive"
"${compose[@]}" exec -T db pg_restore --list <"$tmp/archive" >/dev/null
sha256sum <"$tmp/archive" | cut -d' ' -f1 >"$tmp/digest"
# Publish the dump last, exclusively. An interrupted operation can leave
# orphan companion files but cannot publish an unchecked or partial archive.
[[ ! -e "$out" && ! -L "$out" ]] || { echo "Backup already exists" >&2; exit 2; }
ln -T -- "$tmp/digest" "$out.sha256"
ln -T -- "$tmp/manifest" "$out.manifest.json"
ln -T -- "$tmp/archive" "$out"
printf '%s\n' "$out"
