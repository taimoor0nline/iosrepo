#!/usr/bin/env bash
# Disposable Linux fixture. Requires MIT Kerberos (KDC, local admin and user tools),
# PostgreSQL 16+ with GSS, Python 3, OpenSSL and a published .NET API.
set -euo pipefail
[[ "${CI:-}" == true && $EUID != 0 ]] || { echo 'Run as an unprivileged user in isolated CI' >&2; exit 2; }
dll=${AXONFORGE_TEST_API_DLL:?Set the absolute path to the published Robotics.Api.dll}
[[ "$dll" == /*/Robotics.Api.dll && -f "$dll" ]] || { echo 'Invalid API path' >&2; exit 2; }
repo=$(cd "$(dirname "$0")/../.." && pwd)
umask 077
ulimit -c 0
dir=$(mktemp -d /tmp/axonforge-kerberos.XXXXXXXX)
kdc=
cleanup() {
  if [[ -f "$dir/pg/postmaster.pid" ]]; then pg_ctl -D "$dir/pg" -m fast -w stop >/dev/null || true; fi
  if [[ -n "${kdc:-}" ]]; then kill "$kdc" 2>/dev/null || true; wait "$kdc" 2>/dev/null || true; fi
  rm -rf -- "$dir"
}
trap cleanup EXIT
cd "$dir"
unset ${!PG@} ${!KRB5@}
export HOME="$dir" LC_ALL=C KRB5_CONFIG="$dir/krb5.conf" KRB5_KDC_PROFILE="$dir/kdc.conf"
export PGCONNECT_TIMEOUT=5 PGHOST=localhost PGDATABASE=axonforge PGUSER=axonforge PGGSSENCMODE=require PGSSLMODE=disable
# Reserve distinct unused loopback ports during selection. Startup must still
# succeed for both daemons before any client connects.
read -r PGPORT kdc_port < <(python3 - <<'PY'
import ipaddress, socket
for info in socket.getaddrinfo('localhost', None):
    if not ipaddress.ip_address(info[4][0]).is_loopback:
        raise SystemExit('localhost must resolve to loopback')
with socket.socket() as pg, socket.socket() as kdc, socket.socket(type=socket.SOCK_DGRAM) as udp:
    pg.bind(('127.0.0.1', 0))
    kdc.bind(('127.0.0.1', 0))
    udp.bind(kdc.getsockname())
    print(pg.getsockname()[1], kdc.getsockname()[1])
PY
)
export PGPORT
cat > krb5.conf <<EOF
[libdefaults]
 default_realm = AXONFORGE.TEST
 dns_lookup_kdc = false
 dns_lookup_realm = false
 dns_canonicalize_hostname = false
 rdns = false
 ticket_lifetime = 15m
[realms]
 AXONFORGE.TEST = {
  kdc = 127.0.0.1:$kdc_port
 }
[logging]
 kdc = FILE:$dir/kdc.log
EOF
cat > kdc.conf <<EOF
[kdcdefaults]
 kdc_listen = 127.0.0.1:$kdc_port
 kdc_tcp_listen = 127.0.0.1:$kdc_port
[realms]
 AXONFORGE.TEST = {
  database_name = $dir/principal
  key_stash_file = $dir/stash
 }
EOF
if [[ -n "${AXONFORGE_TEST_KDB_DIR:-}" ]]; then
  printf '[dbmodules]\n db_module_dir = %s\n' "$AXONFORGE_TEST_KDB_DIR" >> kdc.conf
fi
master=$(openssl rand -hex 32)
printf '%s\n%s\n' "$master" "$master" | kdb5_util create -s >/dev/null
unset master
for user in axonforge axonforge_runtime postgres/localhost; do
  kadmin.local -q "addprinc -randkey $user" >/dev/null
  kadmin.local -q "ktadd -k $dir/${user%%/*}.keytab $user" >/dev/null
done
krb5kdc -n > kdc-start.log 2>&1 &
kdc=$!
initdb --username=postgres -A reject -D pg -E UTF8 --no-locale -N >/dev/null
kill -0 "$kdc"
for user in axonforge axonforge_runtime; do
  mkdir -m 700 "$dir/$user"
  refresh=(bash "$repo/deploy/refresh-kerberos-cache.sh" "$dir/$user" "$dir/$user.keytab" "$user@AXONFORGE.TEST")
  "${refresh[@]}" postgres/localhost@AXONFORGE.TEST
  cache="$dir/$user/client.ccache"
  [[ $(stat -c %a "$cache") == 400 ]]
  klist -c "FILE:$cache" > tickets
  grep -q 'postgres/localhost@AXONFORGE.TEST' tickets
  if grep -q 'krbtgt/' tickets; then echo 'TGT in mounted cache' >&2; exit 1; fi
  # A failed refresh must leave a working ticket intact.
  cp "$cache" previous
  if "${refresh[@]}" postgres/unregistered@AXONFORGE.TEST > negative.log 2>&1; then exit 1; fi
  cmp -s previous "$cache"
  rm -- previous
  "${refresh[@]}" postgres/localhost@AXONFORGE.TEST
done
# The migration service has no outbound network access in Compose.
kill "$kdc"
wait "$kdc" || true
kdc=
cat >> pg/postgresql.conf <<EOF
listen_addresses = '127.0.0.1,::1'
port = $PGPORT
unix_socket_directories = ''
krb_server_keyfile = '$dir/postgres.keytab'
EOF
cat > pg/pg_hba.conf <<EOF
hostgssenc axonforge all 127.0.0.1/32 gss include_realm=1 krb_realm=AXONFORGE.TEST map=fixture
hostgssenc axonforge all ::1/128 gss include_realm=1 krb_realm=AXONFORGE.TEST map=fixture
host all all all reject
EOF
cat > pg/pg_ident.conf <<EOF
fixture axonforge@AXONFORGE.TEST axonforge
fixture axonforge_runtime@AXONFORGE.TEST axonforge_runtime
EOF
postgres --single -D "$dir/pg" postgres > setup.log 2>&1 <<EOF
CREATE ROLE axonforge LOGIN;
CREATE ROLE axonforge_runtime LOGIN;
CREATE DATABASE axonforge OWNER axonforge;
EOF
pg_ctl -D "$dir/pg" -l "$dir/pg.log" -w start >/dev/null
export KRB5CCNAME="FILE:$dir/axonforge/client.ccache"
sql=(psql -X -w -v ON_ERROR_STOP=1 -qAt)
verify_ticket() {
  local result
  result=$("${sql[@]}" -c 'SELECT principal FROM pg_stat_gssapi WHERE pid=pg_backend_pid() AND gss_authenticated AND encrypted')
  [[ "$result" == "$PGUSER@AXONFORGE.TEST" ]]
}
# Do not inherit application configuration, connection details or provider secrets.
api() {
  timeout -k 5s 60s env -i PATH="$PATH" HOME="$dir" DOTNET_ROOT="${DOTNET_ROOT:-}" LD_LIBRARY_PATH="${LD_LIBRARY_PATH:-}" \
    KRB5_CONFIG="$KRB5_CONFIG" KRB5CCNAME="$KRB5CCNAME" AXONFORGE_REGISTRY_AUTH=kerberos \
    AXONFORGE_REGISTRY_CONNECTION_FILE="$dir/connection" \
    AXONFORGE_BOOTSTRAP_ORG=11111111-1111-4111-8111-111111111111 \
    AXONFORGE_BOOTSTRAP_WORKSPACE=22222222-2222-4222-8222-222222222222 \
    AXONFORGE_BOOTSTRAP_USERNAME=kerberos-fixture AXONFORGE_BOOTSTRAP_DISPLAY_NAME=Fixture \
    AXONFORGE_BOOTSTRAP_PASSWORD="Fixture-only $(openssl rand -hex 24)" dotnet "$dll" "$1"
}
verify_ticket
printf 'Host=localhost;Port=%s;Database=axonforge;Username=%s\n' "$PGPORT" "$PGUSER" > connection
api --migrate
# Even a correctly mapped owner must not be used for normal API operations.
if api --bootstrap-identity > negative.log 2>&1; then echo 'Owner credentials accepted for runtime' >&2; exit 1; fi
grep -Fq 'Kerberos runtime requires an unprivileged registry login.' negative.log
"${sql[@]}" -f "$repo/deploy/runtime-grants.sql"
export PGUSER=axonforge_runtime
printf 'Host=localhost;Port=%s;Database=axonforge;Username=%s\n' "$PGPORT" "$PGUSER" > connection
# The owner ticket must never authenticate as the runtime role. A fresh process
# also ensures no connection pool can mask a rejected principal.
if api --bootstrap-identity > negative.log 2>&1; then echo 'Owner ticket accepted as runtime' >&2; exit 1; fi
grep -q 'GSSAPI authentication failed for user "axonforge_runtime"' pg.log
if KRB5CCNAME="FILE:$dir/missing.ccache" api --bootstrap-identity > negative.log 2>&1; then
  echo 'Missing ticket accepted' >&2
  exit 1
fi
export KRB5CCNAME="FILE:$dir/axonforge_runtime/client.ccache"
# GSS transport alone is insufficient. Keep this test rule confined to the
# disposable database, loopback, encrypted transport and the restricted role.
mv pg/pg_hba.conf strict.conf
sed 's/ all \(.*\) gss include_realm=.*/ axonforge_runtime \1 trust/' strict.conf > pg/pg_hba.conf
pg_ctl -D "$dir/pg" -l "$dir/pg.log" -w restart >/dev/null
[[ $("${sql[@]}" -c 'SELECT encrypted AND NOT gss_authenticated FROM pg_stat_gssapi WHERE pid=pg_backend_pid()') == t ]]
if api --bootstrap-identity > negative.log 2>&1; then echo 'Unauthenticated GSS transport accepted' >&2; exit 1; fi
grep -Fq 'PostgreSQL did not confirm encrypted Kerberos authentication.' negative.log
mv strict.conf pg/pg_hba.conf
pg_ctl -D "$dir/pg" -l "$dir/pg.log" -w restart >/dev/null
verify_ticket
"${sql[@]}" -f "$repo/tests/deploy/runtime-permissions.sql"
api --bootstrap-identity
[[ $("${sql[@]}" -c "SELECT count(*) FROM identity_accounts WHERE username='kerberos-fixture'") == 1 ]]
echo 'Kerberos migration, encrypted role mapping, rejection and restricted bootstrap passed.'
