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
export Email__Enabled=false
signing_dir=$(mktemp -d)
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$signing_dir/key.pem" 2>/dev/null
export Edge__Enabled=true
export Edge__SigningKeyPath="$signing_dir/key.pem"
trap 'rm -rf -- "$signing_dir"' EXIT
export Logging__LogLevel__Default=Warning
api=(dotnet "${AXONFORGE_TEST_API_DLL:-../src/Robotics.Api/bin/Debug/net10.0/Robotics.Api.dll}")
"${api[@]}" --migrate
"${api[@]}" --bootstrap-identity
unset AXONFORGE_BOOTSTRAP_PASSWORD
# Each independent browser cohort gets a freshly started API process so the
# real per-IP login budget is preserved without throttling fixture setup for
# unrelated scenarios. Keep the disposable database and signing key throughout.
api_pid=
node node_modules/next/dist/bin/next start --hostname 127.0.0.1 --port 3200 > /tmp/axonforge-e2e-web.log 2>&1 &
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
studio_spec=e2e/simvora-provider.spec.ts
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
if (( $# )); then
  if [[ "$*" == *simvora-provider.spec.ts* ]]; then configure_studio_fixture; fi
  start_api
  npx playwright test "$@"
else
  mapfile -t specs < <(find e2e -maxdepth 1 -name '*.spec.ts' ! -path "$studio_spec" -print | sort)
  result=0
  for ((i=0; i<${#specs[@]}; i+=6)); do
    start_api
    npx playwright test --output="test-results/cohort-$((i/6+1))" "${specs[@]:i:6}" || result=1
    stop_api
  done
  configure_studio_fixture
  start_api
  npx playwright test --output=test-results/studio "$studio_spec" || result=1
  exit "$result"
fi
