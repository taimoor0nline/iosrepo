# Shared Linux backup checks. Source only from the deployment scripts.
private_directory() {
  local mode
  [[ "$1" = /* && -d "$1" && -O "$1" && ! -L "$1" ]] || return 1
  mode=$(stat -c %a -- "$1") || return 1
  (( (8#$mode & 077) == 0 ))
}

private_file() {
  local mode
  [[ -f "$1" && -s "$1" && -O "$1" && ! -L "$1" ]] || return 1
  mode=$(stat -c %a -- "$1") || return 1
  (( (8#$mode & 077) == 0 ))
}

verify_archive() {
  local archive="$2" checksum="$1.sha256" actual
  actual=$(sha256sum < "$archive") || return 1
  actual=${actual%% *}
  # An explicitly supplied but empty digest (e.g. a failed lookup) is invalid.
  if [[ -v AXONFORGE_BACKUP_SHA256 && "$AXONFORGE_BACKUP_SHA256" != "$actual" ]]; then return 1; fi
  if [[ -e "$checksum" || -L "$checksum" ]]; then
    private_file "$checksum" && printf '%s\n' "$actual" | cmp -s - "$checksum" || return 1
  elif [[ ! -v AXONFORGE_BACKUP_SHA256 ]]; then
    return 1
  fi
  "${compose[@]}" exec -T db pg_restore --list < "$archive" >/dev/null
}
