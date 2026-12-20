#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${1:?Usage: bash deploy/backup.sh /absolute/private/backup-dir}"
dest="$1"
[[ "$dest" = /* && -d "$dest" ]] || { echo "Provide an existing absolute private backup directory" >&2; exit 2; }
compose=(docker compose -f "$(dirname "$0")/compose.yaml")
stamp=$(date -u +%Y%m%dT%H%M%SZ)
out="$dest/axonforge-$stamp.dump"
[[ ! -e "$out" ]] || { echo "Backup already exists" >&2; exit 2; }
tmp=$(mktemp "$dest/.axonforge-$stamp.XXXXXX")
trap 'rm -f -- "$tmp"' EXIT
"${compose[@]}" exec -T db pg_dump -U axonforge -d axonforge -Fc >"$tmp"
"${compose[@]}" exec -T db pg_restore --list <"$tmp" >/dev/null
# hard link creates the final file exclusively, never overwriting a prior backup
ln -- "$tmp" "$out"
echo "$out"
