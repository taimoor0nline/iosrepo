#!/usr/bin/env bash
set -euo pipefail
: "${1:?Usage: bash deploy/verify-backup.sh /absolute/private/backup.dump}"
here=$(dirname "$0")
source "$here/backup-integrity.sh"
compose=(docker compose -f "$here/compose.yaml")
private_directory "$(dirname -- "$1")" && private_file "$1" && verify_archive "$1" "$1" ||
  { echo "Private backup, checksum or archive validation failed" >&2; exit 2; }
if [[ -e "$1.manifest.json" || -L "$1.manifest.json" ]]; then
  private_file "$1.manifest.json" && python3 "$here/recovery_manifest.py" verify "$1" "$1.manifest.json" ||
    { echo "Backup manifest verification failed" >&2; exit 2; }
  echo "Backup checksum, archive listing and release manifest verified."
elif [[ -v AXONFORGE_BACKUP_MANIFEST_SHA256 || ! -v AXONFORGE_BACKUP_SHA256 ]]; then
  echo "Recovery manifest required" >&2
  exit 2
else
  echo "Legacy backup checksum and archive listing verified; not eligible for manifest-bound restoration."
fi
