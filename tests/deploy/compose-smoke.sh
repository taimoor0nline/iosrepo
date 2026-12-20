#!/usr/bin/env bash
# Disposable CI-only deployment/recovery exercise. Never point at a customer database.
set -euo pipefail
[[ "${CI:-}" == true ]] || { echo "Run only on an isolated CI runner" >&2; exit 2; }
cd "$(dirname "$0")/../.."
umask 077
temp_dir=$(mktemp -d)
export COMPOSE_PROJECT_NAME="axonforge_smoke_$(date +%s)_$$"
export AXONFORGE_DB_PASSWORD_FILE="$temp_dir/db-password"
export AXONFORGE_REGISTRY_CONNECTION_HOST_FILE="$temp_dir/registry-connection"
export AXONFORGE_WEB_ORIGIN="https://axonforge.invalid"
export AXONFORGE_TRUSTED_PROXY_IP=""
password=$(openssl rand -hex 24)
printf '%s\n' "$password" > "$AXONFORGE_DB_PASSWORD_FILE"
printf 'Host=db;Database=axonforge;Username=axonforge;Password=%s\n' "$password" > "$AXONFORGE_REGISTRY_CONNECTION_HOST_FILE"
unset password
# File-backed Compose secrets are bind mounts; the enclosing host directory
# is private. Container service user needs read access to the disposable secret.
chmod 0444 "$AXONFORGE_DB_PASSWORD_FILE" "$AXONFORGE_REGISTRY_CONNECTION_HOST_FILE"
compose=(docker compose -f deploy/compose.yaml)
cleanup() {
  result=$?
  trap - EXIT
  if ((result)); then "${compose[@]}" ps -a || true; fi
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
  rm -rf -- "$temp_dir"
  exit "$result"
}
trap cleanup EXIT
"${compose[@]}" config --quiet
"${compose[@]}" build
"${compose[@]}" up -d
for i in $(seq 1 120); do
  if curl --max-time 3 -fsS http://127.0.0.1:5080/health/ready >/dev/null 2>&1 &&
     curl --max-time 3 -fsS http://127.0.0.1:3000/login >/dev/null 2>&1; then break; fi
  sleep 1
done
curl -fsS http://127.0.0.1:5080/health/live | grep -q '"live"'
curl -fsS http://127.0.0.1:5080/health/ready | grep -q '"ready"'
test "$(curl -s -o /dev/null -w '%{http_code}' http://127.0.0.1:5080/api/v1/identity/me)" = 401
curl -fsSD "$temp_dir/api-headers" -o /dev/null http://127.0.0.1:5080/health/live
grep -qi '^cache-control: no-store' "$temp_dir/api-headers"
grep -qi "^content-security-policy: default-src 'none'" "$temp_dir/api-headers"
curl -fsSD "$temp_dir/web-headers" -o "$temp_dir/login.html" http://127.0.0.1:3000/login
grep -qi "content-security-policy: .*nonce-" "$temp_dir/web-headers"
grep -qi '^strict-transport-security:' "$temp_dir/web-headers"
for service in db engine; do
  bindings=$(docker inspect --format '{{json .HostConfig.PortBindings}}' "$("${compose[@]}" ps -q "$service")")
  [[ "$bindings" == '{}' || "$bindings" == 'null' ]]
done
for service in api web engine; do
  id=$("${compose[@]}" ps -q "$service")
  user=$(docker inspect --format '{{.Config.User}}' "$id")
  [[ -n "$user" && "$user" != root && "$user" != 0 ]]
  docker inspect --format '{{json .HostConfig.CapDrop}}' "$id" | grep -qi '"ALL"'
done
# Schema + known row exercise: restore the actual migrated database plus a
# sentinel into a fresh target; no operation points at a non-disposable DB.
"${compose[@]}" exec -T db psql -v ON_ERROR_STOP=1 -U axonforge -d axonforge -c "CREATE TABLE release_smoke (value text NOT NULL); INSERT INTO release_smoke VALUES ('recovery-fixture');"
mkdir -m 700 "$temp_dir/backups"
dump=$(bash deploy/backup.sh "$temp_dir/backups")
test -s "$dump"
test "$(stat -c %a "$dump")" = 600
bash deploy/restore-disposable.sh "$dump" axonforge_restore_ci
restored=$("${compose[@]}" exec -T db psql -v ON_ERROR_STOP=1 -U axonforge -d axonforge_restore_ci -Atc 'SELECT value FROM release_smoke')
test "$restored" = recovery-fixture
test "$("${compose[@]}" exec -T db psql -U axonforge -d axonforge_restore_ci -Atc 'SELECT count(*) FROM "__EFMigrationsHistory"')" -gt 0
if bash deploy/restore-disposable.sh "$dump" axonforge_restore_ci; then echo "Existing restore target was overwritten" >&2; exit 1; fi
if bash deploy/restore-disposable.sh "$dump" axonforge; then echo "Production database target accepted" >&2; exit 1; fi
echo "Compose smoke, boundary, health, backup and disposable restore checks passed."
