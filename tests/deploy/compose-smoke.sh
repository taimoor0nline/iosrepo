#!/usr/bin/env bash
# Disposable CI-only deployment/recovery exercise. Never point at a customer database.
set -euo pipefail
[[ "${CI:-}" == true ]] || { echo "Run only on an isolated CI runner" >&2; exit 2; }
cd "$(dirname "$0")/../.."
umask 077
browser=${AXONFORGE_COMPOSE_BROWSER:-0}
[[ "$browser" == 0 || "$browser" == 1 ]] || { echo "AXONFORGE_COMPOSE_BROWSER must be 0 or 1" >&2; exit 2; }
export AXONFORGE_WEB_ORIGIN="https://axonforge.invalid"
if [[ "$browser" == 1 ]]; then
  # Opt in to the browser fixture's local TLS terminator, never an insecure cookie.
  export AXONFORGE_WEB_ORIGIN="https://127.0.0.1:3443"
  command -v node >/dev/null
  [[ -d web/node_modules/@playwright/test ]] || {
    echo "Install the locked web dependencies and Chromium before the browser smoke test" >&2
    exit 2
  }
  if [[ -n "${AXONFORGE_BROWSER_EVIDENCE_DIR:-}" ]]; then
    [[ -d "$AXONFORGE_BROWSER_EVIDENCE_DIR" && -w "$AXONFORGE_BROWSER_EVIDENCE_DIR" ]] || {
      echo "Specify an existing, writable browser evidence directory" >&2
      exit 2
    }
  fi
fi
temp_dir=$(mktemp -d)
export COMPOSE_PROJECT_NAME="axonforge_smoke_$(date +%s)_$$"
export AXONFORGE_DB_PASSWORD_FILE="$temp_dir/db-password"
export AXONFORGE_REGISTRY_CONNECTION_HOST_FILE="$temp_dir/registry-connection"
export AXONFORGE_TRUSTED_PROXY_IP=""
unset AXONFORGE_RUNTIME_CONNECTION_HOST_FILE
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
python3 deploy/check_release.py --mode standalone > "$temp_dir/standalone.json"
python3 deploy/check_release.py --mode standalone --expect "$temp_dir/standalone.json" >/dev/null
# Schema + known row exercise: restore the actual migrated database plus a
# sentinel into a fresh target; no operation points at a non-disposable DB.
"${compose[@]}" exec -T db psql -v ON_ERROR_STOP=1 -U axonforge -d axonforge -c "CREATE TABLE release_smoke (value text NOT NULL); INSERT INTO release_smoke VALUES ('recovery-fixture');"
mkdir -m 700 "$temp_dir/backups"
dump=$(bash deploy/backup.sh "$temp_dir/backups")
test -s "$dump"
test "$(stat -c %a "$dump")" = 600
test "$(stat -c %a "$dump.sha256")" = 600
test "$(stat -c %a "$dump.manifest.json")" = 600
bash deploy/verify-backup.sh "$dump"
if AXONFORGE_BACKUP_SHA256=$(printf '%064d' 0) bash deploy/restore-disposable.sh "$dump" axonforge_restore_rejected; then
  echo "Wrong external backup checksum accepted" >&2
  exit 1
fi
manifest_hash=$(sha256sum < "$dump.manifest.json" | cut -d' ' -f1)
AXONFORGE_BACKUP_MANIFEST_SHA256="$manifest_hash" \
  bash deploy/restore-disposable.sh "$dump" axonforge_restore_ci > "$temp_dir/recovery-receipt.json"
python3 - "$temp_dir/recovery-receipt.json" <<'PYTHON'
import json,sys
with open(sys.argv[1]) as stream:
    receipt=json.load(stream)
assert receipt["state"]=="disposable-restore-verified"
assert receipt["databaseReadiness"]=="verified" and receipt["applicationReadiness"]=="not-checked"
assert receipt["independentManifestVerified"] and receipt["evidenceIntegrity"]=="verified"
assert receipt["tablesChecked"] > 0 and receipt["scopedTablesChecked"] > 0
PYTHON
restored=$("${compose[@]}" exec -T db psql -v ON_ERROR_STOP=1 -U axonforge -d axonforge_restore_ci -Atc 'SELECT value FROM release_smoke')
test "$restored" = recovery-fixture
test "$("${compose[@]}" exec -T db psql -U axonforge -d axonforge_restore_ci -Atc 'SELECT count(*) FROM "__EFMigrationsHistory"')" -gt 0
if bash deploy/restore-disposable.sh "$dump" axonforge_restore_ci; then echo "Existing restore target was overwritten" >&2; exit 1; fi
if bash deploy/restore-disposable.sh "$dump" axonforge; then echo "Production database target accepted" >&2; exit 1; fi
# Provision a disposable unprivileged login. The integrated overlay, bootstrap
# and load checks below exercise the restricted connection and new grants.
export AXONFORGE_RUNTIME_CONNECTION_HOST_FILE="$temp_dir/runtime-connection"
runtime_password=$(openssl rand -hex 24)
printf 'Host=db;Database=axonforge;Username=axonforge_runtime;Password=%s\n' "$runtime_password" > "$AXONFORGE_RUNTIME_CONNECTION_HOST_FILE"
chmod 0444 "$AXONFORGE_RUNTIME_CONNECTION_HOST_FILE"
psql=("${compose[@]}" exec -T db psql -X -v ON_ERROR_STOP=1 -U axonforge -d axonforge)
printf "CREATE ROLE axonforge_runtime LOGIN PASSWORD '%s';\n" "$runtime_password" | "${psql[@]}"
unset runtime_password
"${psql[@]}" < deploy/runtime-grants.sql
"${psql[@]}" < tests/deploy/runtime-permissions.sql
# Exercise the opt-in overlay without touching live providers.
export AXONFORGE_INTEGRATION_CONFIG_DIR="$temp_dir/integrations"
mkdir -p "$AXONFORGE_INTEGRATION_CONFIG_DIR"
chmod 0755 "$AXONFORGE_INTEGRATION_CONFIG_DIR"
openssl rand -base64 32 > "$AXONFORGE_INTEGRATION_CONFIG_DIR/email.key"
printf '%s\n' '{"Email":{"Enabled":true,"Host":"smtp.example.invalid","Port":587,"Sender":"fixture@example.invalid","EncryptionKeyFile":"/run/axonforge/integrations/email.key"},"Simvora":{"Enabled":true,"BaseUrl":"https://simvora.example.invalid","Mappings":[{"OrganizationId":"33333333-3333-4333-8333-333333333333","WorkspaceId":"44444444-4444-4444-8444-444444444444","ProviderWorkspaceId":"fixture-other","TokenFile":"/run/axonforge/integrations/simvora.token"}]}}' > "$AXONFORGE_INTEGRATION_CONFIG_DIR/config.json"
chmod 0444 "$AXONFORGE_INTEGRATION_CONFIG_DIR/"*
integrated=(docker compose -f deploy/compose.yaml -f deploy/compose.integrated.yaml)
"${integrated[@]}" config --quiet
"${integrated[@]}" up -d --force-recreate api web
for i in $(seq 1 90); do
  if curl --max-time 3 -fsS http://127.0.0.1:5080/health/ready >/dev/null 2>&1 &&
     curl --max-time 3 -fsS http://127.0.0.1:3000/login >/dev/null 2>&1; then break; fi
  sleep 1
done
curl -fsS http://127.0.0.1:5080/health/ready | grep -q '"ready"'
python3 deploy/check_release.py --mode integrated > "$temp_dir/integrated.json"
"${integrated[@]}" run --rm --no-deps \
  -e AXONFORGE_BOOTSTRAP_ORG=11111111-1111-4111-8111-111111111111 \
  -e AXONFORGE_BOOTSTRAP_WORKSPACE=22222222-2222-4222-8222-222222222222 \
  -e AXONFORGE_BOOTSTRAP_USERNAME=overlay-fixture \
  -e AXONFORGE_BOOTSTRAP_DISPLAY_NAME=OverlayFixture \
  -e 'AXONFORGE_BOOTSTRAP_PASSWORD=Fixture only password for overlay 42' api --bootstrap-identity
token=$(curl -fsS -H 'Content-Type: application/json' -d '{"username":"overlay-fixture","password":"Fixture only password for overlay 42"}' http://127.0.0.1:5080/api/v1/identity/login | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])')
curl -fsS -H "Authorization: Bearer $token" http://127.0.0.1:5080/api/v1/email/settings | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d=={"enabled":True,"sender":"fixture@example.invalid"}'
curl -fsS -H "Authorization: Bearer $token" http://127.0.0.1:5080/api/v1/integrations/simvora/capabilities | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["state"]=="unmapped" and not d["catalogEnabled"]'
# A known planar calculation verifies the production API can reach the isolated Rust service.
curl -fsS -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
  -d '{"link1":0.12,"link2":0.10,"shoulder":0,"elbow":0}' http://127.0.0.1:5080/kinematics/forward |
  python3 -c 'import json,math,sys; p=json.load(sys.stdin); sys.exit(0 if math.isclose(p["x"],0.22) and abs(p["y"]) < 1e-9 else "Unexpected engine coordinates")'
# A separate organization/workspace proves isolation under real HTTP load.
"${integrated[@]}" run --rm --no-deps \
  -e AXONFORGE_ORGANIZATION_NAME="QA Fixture Organization" \
  -e AXONFORGE_WORKSPACE_NAME="QA Fixture Workspace" \
  -e AXONFORGE_BOOTSTRAP_ORG=55555555-5555-4555-8555-555555555555 \
  -e AXONFORGE_BOOTSTRAP_WORKSPACE=66666666-6666-4666-8666-666666666666 \
  -e AXONFORGE_BOOTSTRAP_USERNAME=qa-other \
  -e AXONFORGE_BOOTSTRAP_DISPLAY_NAME=QAOtherFixture \
  -e 'AXONFORGE_BOOTSTRAP_PASSWORD=Fixture only password for QA other 43' api --provision-workspace
other_token=$(curl -fsS -H 'Content-Type: application/json' -d '{"username":"qa-other","password":"Fixture only password for QA other 43"}' http://127.0.0.1:5080/api/v1/identity/login | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])')
load_result=0
printf '{"a":"%s","b":"%s"}\n' "$token" "$other_token" | python3 tests/deploy/qa_load.py || load_result=$?
unset token other_token
if [[ "$browser" == 1 ]]; then
  node web/scripts/compose-browser.mjs
fi
# Collect independent browser evidence even if the latency budget is exceeded.
(( load_result == 0 )) || exit "$load_result"
echo "Compose standalone and integrated overlay, boundary, health, backup and disposable restore checks passed."
