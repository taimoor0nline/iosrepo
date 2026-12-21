#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${1:?Usage: bash deploy/restore-disposable.sh /absolute/private/backup.dump axonforge_restore_NAME}"
: "${2:?Provide a new disposable database name with axonforge_restore_ prefix}"
here=$(dirname "$0")
source "$here/backup-integrity.sh"
[[ "$2" =~ ^axonforge_restore_[a-z0-9_]{1,32}$ ]] && private_directory "$(dirname -- "$1")" && private_file "$1" ||
  { echo "Invalid private backup or disposable target" >&2; exit 2; }
compose=(docker compose -f "$here/compose.yaml")
# Verify and restore the same private snapshot even if the original path changes.
snapshot=$(mktemp "${TMPDIR:-/tmp}/axonforge-restore.XXXXXXXX")
trap 'rm -f -- "$snapshot"' EXIT
cp --reflink=auto -- "$1" "$snapshot"
verify_archive "$1" "$snapshot" || { echo "Backup checksum or archive verification failed" >&2; exit 2; }
# createdb fails if the target exists; never drop or overwrite any database.
"${compose[@]}" exec -T db createdb -U axonforge "$2"
"${compose[@]}" exec -T db pg_restore --single-transaction --exit-on-error --no-owner --no-privileges -U axonforge -d "$2" <"$snapshot"
state=$("${compose[@]}" exec -T db psql -X -v ON_ERROR_STOP=1 -U axonforge -d "$2" -Atc "
  SELECT CASE WHEN EXISTS (SELECT 1 FROM \"__EFMigrationsHistory\") AND NOT EXISTS (
    SELECT 1 FROM stored_evidence_artifacts a LEFT JOIN engineering_records e
      ON (e.organization_id,e.workspace_id,e.id)=(a.organization_id,a.workspace_id,a.record_id)
    WHERE e.id IS NULL OR a.digest IS NULL OR e.digest IS DISTINCT FROM a.digest
      OR encode(sha256(a.payload),'hex') IS DISTINCT FROM a.digest
  ) THEN 'verified' ELSE 'invalid' END;")
[[ "$state" == verified ]] || { echo "Disposable restore failed migration or evidence integrity checks" >&2; exit 1; }
echo "Restored into disposable database $2. Independently validate data and application access before any promotion."
