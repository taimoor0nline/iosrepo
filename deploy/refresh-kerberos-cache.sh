#!/usr/bin/env bash
# Run on the credential host. Only the database service ticket goes in the bind mount.
set -euo pipefail
umask 077
[[ $# == 4 ]] || {
  echo 'Usage: refresh-kerberos-cache.sh DIRECTORY KEYTAB CLIENT@REALM SERVICE/HOST@REALM' >&2
  exit 2
}
source "$(dirname "$0")/backup-integrity.sh"
dir=$1
keytab=$2
client=$3
service=$4
if ! private_directory "$dir" || [[ "$keytab" != /* ]] || ! private_file "$keytab"; then
  echo 'Use a private directory and a private keytab owned by this account.' >&2
  exit 2
fi
dir=$(realpath -e -- "$dir")
keytab=$(realpath -e -- "$keytab")
if [[ "$keytab" == "$dir/"* || "$client" != ?*@?* || "$client" == -* ||
      "$service" != ?*/?*@?* || "$service" == -* ]]; then
  echo 'Keep the keytab outside the mount and specify both principals with realms.' >&2
  exit 2
fi
# Keep the ticket-granting ticket outside the mounted directory. Replace the
# read-only service cache atomically on the same filesystem after issuance.
private=$(mktemp -d /tmp/axonforge-issuer.XXXXXXXX)
stage=
cleanup() {
  rm -rf -- "$private"
  if [[ -n "$stage" ]]; then rm -rf -- "$stage"; fi
}
trap cleanup EXIT
stage=$(mktemp -d "$dir/.issue.XXXXXXXX")
timeout 30s kinit -F -k -t "$keytab" -c "FILE:$private/tgt" "$client"
timeout 30s kvno -q -c "FILE:$private/tgt" --out-cache "FILE:$stage/service" "$service"
private_file "$stage/service"
chmod 0400 "$stage/service"
mv -fT -- "$stage/service" "$dir/client.ccache"
