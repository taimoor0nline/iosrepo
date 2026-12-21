#!/usr/bin/env bash
set -euo pipefail
: "${1:?Usage: bash deploy/verify-backup.sh /absolute/private/backup.dump}"
here=$(dirname "$0")
source "$here/backup-integrity.sh"
compose=(docker compose -f "$here/compose.yaml")
private_directory "$(dirname -- "$1")" && private_file "$1" && verify_archive "$1" "$1" ||
  { echo "Private backup, checksum or archive validation failed" >&2; exit 2; }
echo "Backup checksum and archive listing verified."
