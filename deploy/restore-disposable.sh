#!/usr/bin/env bash
set -euo pipefail
: "${1:?Usage: bash deploy/restore-disposable.sh /private/backup.dump axonforge_restore_NAME}"
: "${2:?Provide a new disposable database name with axonforge_restore_ prefix}"
[[ "$2" =~ ^axonforge_restore_[a-z0-9_]{1,32}$ && -f "$1" ]] || { echo "Invalid backup or disposable target" >&2; exit 2; }
compose=(docker compose -f "$(dirname "$0")/compose.yaml")
"${compose[@]}" exec -T db pg_restore --list <"$1" >/dev/null
# createdb fails if the target exists; never drop or overwrite production or existing databases.
"${compose[@]}" exec -T db createdb -U axonforge "$2"
"${compose[@]}" exec -T db pg_restore --single-transaction --exit-on-error --no-owner --no-privileges -U axonforge -d "$2" <"$1"
echo "Restored into disposable database $2. Independently validate data and application access before any promotion."
