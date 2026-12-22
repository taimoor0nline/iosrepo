#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${1:?Usage: bash deploy/restore-disposable.sh /absolute/private/backup.dump axonforge_restore_NAME}"
: "${2:?Provide a new disposable database name with axonforge_restore_ prefix}"
here=$(dirname "$0")
source "$here/backup-integrity.sh"
[[ "$2" =~ ^axonforge_restore_[a-z0-9_]{1,32}$ ]] && private_directory "$(dirname -- "$1")" &&
  private_file "$1" && private_file "$1.manifest.json" ||
  { echo "Invalid private backup, missing manifest or disposable target" >&2; exit 2; }
compose=(docker compose -f "$here/compose.yaml")
# Verify and restore the same private snapshots even if original paths change.
snapshot=$(mktemp -d "${TMPDIR:-/tmp}/axonforge-restore.XXXXXXXX")
trap 'rm -f -- "$snapshot/archive" "$snapshot/manifest"; rmdir -- "$snapshot"' EXIT
cp --reflink=auto -- "$1" "$snapshot/archive"
cp -- "$1.manifest.json" "$snapshot/manifest"
verify_archive "$1" "$snapshot/archive" || { echo "Backup checksum or archive verification failed" >&2; exit 2; }
python3 "$here/recovery_manifest.py" preflight "$snapshot/archive" "$snapshot/manifest"
# createdb fails if the target exists; never drop or overwrite any database.
# template0 is the pristine cluster template, not a user-customized template1.
"${compose[@]}" exec -T db createdb -U axonforge -T template0 "$2"
if ! "${compose[@]}" exec -T db pg_restore --single-transaction --exit-on-error --no-owner --no-privileges -U axonforge -d "$2" <"$snapshot/archive" ||
   ! python3 "$here/recovery_manifest.py" compare "$snapshot/archive" "$snapshot/manifest" "$2"; then
  echo "Disposable restore failed. Quarantine $2 for inspection and operator cleanup; no acceptance receipt generated." >&2
  exit 1
fi
