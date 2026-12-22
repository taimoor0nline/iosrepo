#!/usr/bin/env bash
set -euo pipefail
# Run only against a new disposable database. No production credentials or data.
: "${ConnectionStrings__Registry:?Set a disposable database connection}"
export AXONFORGE_BOOTSTRAP_ORG=11111111-1111-4111-8111-111111111111
export AXONFORGE_BOOTSTRAP_WORKSPACE=22222222-2222-4222-8222-222222222222
export AXONFORGE_BOOTSTRAP_USERNAME=e2e-admin
export AXONFORGE_BOOTSTRAP_DISPLAY_NAME="E2E Administrator"
export AXONFORGE_E2E_PASSWORD="Fixture only administrator password 42"
export AXONFORGE_BOOTSTRAP_PASSWORD="$AXONFORGE_E2E_PASSWORD"
export AXONFORGE_API_URL=http://127.0.0.1:5080
export AXONFORGE_WEB_ORIGIN=http://127.0.0.1:3200
export AXONFORGE_INSECURE_LOCAL_COOKIE=true
export Email__Enabled=false OperationalAlerts__Enabled=false
# All scenarios share a disposable registry and loopback address. Explicitly
# widen only this test fixture's IP login budget; production defaults remain 20.
export ApiRateLimits__LoginPerMinute=1200
signing_dir=$(mktemp -d)
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$signing_dir/key.pem" 2>/dev/null
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$signing_dir/audit.pem" 2>/dev/null
chmod 600 "$signing_dir/audit.pem"
export AuditExport__SigningKeyFile="$signing_dir/audit.pem"
export Edge__Enabled=true
export Edge__SigningKeyPath="$signing_dir/key.pem"
trap 'rm -rf -- "$signing_dir"' EXIT
export Logging__LogLevel__Default=Warning
api=(dotnet "${AXONFORGE_TEST_API_DLL:-../src/Robotics.Api/bin/Debug/net10.0/Robotics.Api.dll}")
# Only migration may use the disposable schema owner. Keep bootstrap and the
# browser workload under the supplied runtime role.
ConnectionStrings__Registry="${AXONFORGE_TEST_MIGRATION_DB:-$ConnectionStrings__Registry}" "${api[@]}" --migrate
unset AXONFORGE_TEST_MIGRATION_DB
"${api[@]}" --bootstrap-identity
unset AXONFORGE_BOOTSTRAP_PASSWORD
# Keep independent browser cohorts isolated from provider configurations.
# The database, signing keys and shared rate windows survive API restarts.
api_pid=
if [[ -n "${AXONFORGE_TEST_STANDALONE_DIR:-}" ]]; then
  # Exercise the exact server and static tree copied to the production web image.
  [[ -f "$AXONFORGE_TEST_STANDALONE_DIR/server.js" && -d "$AXONFORGE_TEST_STANDALONE_DIR/.next/static" ]] || {
    echo "Expected server.js and .next/static in the standalone directory" >&2
    exit 2
  }
  NODE_ENV=production HOSTNAME=127.0.0.1 PORT=3200 node "$AXONFORGE_TEST_STANDALONE_DIR/server.js" > /tmp/axonforge-e2e-web.log 2>&1 &
else
  node node_modules/next/dist/bin/next start --hostname 127.0.0.1 --port 3200 > /tmp/axonforge-e2e-web.log 2>&1 &
fi
web_pid=$!
stop_api() {
  if [[ -n "$api_pid" ]]; then
    kill "$api_pid" 2>/dev/null || true
    wait "$api_pid" 2>/dev/null || true
    api_pid=
  fi
}
cleanup() {
  stop_api
  kill "$web_pid" 2>/dev/null || true
  wait "$web_pid" 2>/dev/null || true
  rm -rf -- "$signing_dir"
}
trap cleanup EXIT
start_api() {
  local i
  "${api[@]}" --urls "$AXONFORGE_API_URL" > /tmp/axonforge-e2e-api.log 2>&1 &
  api_pid=$!
  for i in {1..60}; do
    if curl -fsS http://127.0.0.1:3200/login >/dev/null 2>&1 && curl -s -o /dev/null -w '%{http_code}' "$AXONFORGE_API_URL/api/v1/identity/me" | grep -q '^401$'; then return 0; fi
    if ! kill -0 "$api_pid" 2>/dev/null; then break; fi
    sleep 1
  done
  cat /tmp/axonforge-e2e-api.log >&2
  return 1
}
alerts_spec=e2e/operational-alerts.spec.ts
configure_alert_fixture() {
  # Separate process settings; no messages are expected with disabled
  # providers and no overdue retention in this isolated fixture.
  # The loopback-only endpoint must never be used as a production relay.
  export Email__Enabled=true OperationalAlerts__Enabled=true
  export OperationalAlerts__IntervalMinutes=1 OperationalAlerts__EscalationMinutes=2
  export Email__Host=127.0.0.1 Email__Port=1 Email__Sender=sender@example.invalid
  openssl rand -base64 32 > "$signing_dir/alerts-email.key"
  chmod 600 "$signing_dir/alerts-email.key"
  export Email__EncryptionKeyFile="$signing_dir/alerts-email.key"
}
platform_spec=e2e/platform-admin.spec.ts
switch_spec=e2e/workspace-switch.spec.ts
configure_platform_fixture() {
  # A separate home workspace keeps seat accounting independent of the other cohorts.
  export AXONFORGE_BOOTSTRAP_ORG=55555555-5555-4555-8555-555555555555
  export AXONFORGE_BOOTSTRAP_WORKSPACE=66666666-6666-4666-8666-666666666666
  export AXONFORGE_BOOTSTRAP_USERNAME=host-admin
  export AXONFORGE_BOOTSTRAP_DISPLAY_NAME="Host Administrator"
  AXONFORGE_ORGANIZATION_NAME="Platform Host" AXONFORGE_WORKSPACE_NAME="Operations" \
    AXONFORGE_BOOTSTRAP_PASSWORD="$AXONFORGE_E2E_PASSWORD" "${api[@]}" --provision-workspace || return 1
  local pin
  pin=$("${api[@]}" --platform-admin-pin) || return 1
  [[ "$pin" =~ ^[a-f0-9-]{36}:[a-f0-9]{64}$ ]] || return 1
  export PlatformAdministration__Administrators__0__OrganizationId="$AXONFORGE_BOOTSTRAP_ORG"
  export PlatformAdministration__Administrators__0__WorkspaceId="$AXONFORGE_BOOTSTRAP_WORKSPACE"
  export PlatformAdministration__Administrators__0__ActorId="${pin%:*}"
  export PlatformAdministration__Administrators__0__CredentialStamp="${pin#*:}"
  export Seats__DefaultLimit=3 AXONFORGE_E2E_PLATFORM=1
}
studio_spec=e2e/simvora-provider.spec.ts
core_spec=e2e/coreplatform-provider.spec.ts
configure_core_fixture() {
  export DOTNET_ENVIRONMENT=Development ASPNETCORE_ENVIRONMENT=Development
  export Commercial__Enabled=true Commercial__AllowLoopbackFixture=true
  export Commercial__BaseUrl=http://127.0.0.1:5190
  export Commercial__DirectoryEnabled=true Commercial__FeatureCode=axonforge.capture
  export Commercial__UsageDeliveryEnabled=true Commercial__UsageMetricCode=axonforge.samples
  export Commercial__ScheduledUsageDeliveryEnabled=false Commercial__UsageStartUtc=2026-01-01T00:00:00Z
  export Commercial__Mappings__0__OrganizationId="$AXONFORGE_BOOTSTRAP_ORG"
  export Commercial__Mappings__0__WorkspaceId="$AXONFORGE_BOOTSTRAP_WORKSPACE"
  export Commercial__Mappings__0__TenantId=44444444-4444-4444-8444-444444444444
  export Commercial__Mappings__0__KeyFile="$signing_dir/product"
  export Commercial__Mappings__0__UsageReadTokenFile="$signing_dir/usage"
}
configure_studio_fixture() {
  # Only this cohort may use the local HTTP provider. Its token never reaches Next.
  export DOTNET_ENVIRONMENT=Development ASPNETCORE_ENVIRONMENT=Development
  export Simvora__Enabled=true Simvora__ResultsEnabled=true Simvora__AllowLoopbackFixture=true
  export Simvora__BaseUrl=http://127.0.0.1:5189
  export Simvora__Mappings__0__OrganizationId="$AXONFORGE_BOOTSTRAP_ORG"
  export Simvora__Mappings__0__WorkspaceId="$AXONFORGE_BOOTSTRAP_WORKSPACE"
  export Simvora__Mappings__0__ProviderWorkspaceId=33333333-3333-4333-8333-333333333333
  export Simvora__Mappings__0__ExternalOrganizationId=studio-fixture
  export Simvora__Mappings__0__TokenFile="$signing_dir/provider"
  openssl rand -hex 32 > "$signing_dir/provider"
}
# Keep provider configuration isolated from Next, standalone tests and each other.
run_provider() (
  trap stop_api EXIT
  "$1" || exit 1
  shift
  start_api || exit 1
  npx playwright test "$@"
)
if (( $# )); then
  if [[ "${AXONFORGE_E2E_ALERTS_ENABLED:-0}" == 1 && "$*" == *operational-alerts.spec.ts* ]]; then configure_alert_fixture
  elif [[ "$*" == *simvora-provider.spec.ts* ]]; then configure_studio_fixture
  elif [[ "$*" == *coreplatform-provider.spec.ts* ]]; then configure_core_fixture
  elif [[ "$*" == *platform-admin.spec.ts* || "$*" == *workspace-switch.spec.ts* ]]; then configure_platform_fixture
  fi
  start_api
  npx playwright test "$@"
else
  mapfile -t specs < <(find e2e -maxdepth 1 -name '*.spec.ts' ! -path "$studio_spec" ! -path "$core_spec" ! -path "$platform_spec" ! -path "$switch_spec" -print | sort)
  result=0
  for ((i=0; i<${#specs[@]}; i+=6)); do
    start_api
    npx playwright test --output="test-results/cohort-$((i/6+1))" "${specs[@]:i:6}" || result=1
    stop_api
  done
  run_provider configure_alert_fixture --output=test-results/alerts-enabled "$alerts_spec" || result=1
  run_provider configure_studio_fixture --output=test-results/studio "$studio_spec" || result=1
  run_provider configure_core_fixture --output=test-results/core "$core_spec" || result=1
  run_provider configure_platform_fixture --output=test-results/platform "$platform_spec" "$switch_spec" || result=1
  exit "$result"
fi
