#!/usr/bin/env bash
# Standalone disposable recovery drill when Compose is unavailable. Requires
# PostgreSQL 16 binaries on PATH, run as an unprivileged account.
set -euo pipefail
umask 077
cd "$(dirname "$0")/../.."
root=$(mktemp -d)
export PGHOST=127.0.0.1 PGPORT=55469 PGUSER=axonforge
unset PGSERVICE PGSERVICEFILE PGHOSTADDR PGPASSWORD AXONFORGE_BACKUP_SHA256
trap 'pg_ctl -D "$root/db" -m fast stop >/dev/null 2>&1 || true; rm -rf -- "$root"' EXIT
openssl rand -hex 32 > "$root/password"
export PGPASSFILE="$root/pgpass"
printf '127.0.0.1:%s:*:axonforge:%s\n' "$PGPORT" "$(<"$root/password")" > "$PGPASSFILE"
initdb -A scram-sha-256 --pwfile="$root/password" -U axonforge -D "$root/db" >/dev/null
pg_ctl -D "$root/db" -l "$root/log" -o "-h 127.0.0.1 -k '' -p $PGPORT" start >/dev/null || { cat "$root/log"; exit 1; }
createdb axonforge
psql -X -v ON_ERROR_STOP=1 -d axonforge <<'SQL'
CREATE TABLE "__EFMigrationsHistory" (id int);
INSERT INTO "__EFMigrationsHistory" VALUES (1);
CREATE TABLE engineering_records(organization_id int,workspace_id int,id int,digest text);
CREATE TABLE stored_evidence_artifacts(organization_id int,workspace_id int,record_id int,digest text,payload bytea);
INSERT INTO engineering_records VALUES (1,1,1,encode(sha256('fixture'::bytea),'hex'));
INSERT INTO stored_evidence_artifacts SELECT 1,1,1,digest,'fixture'::bytea FROM engineering_records;
SQL
# Exercise the actual scripts with only the docker-compose transport replaced.
cat > "$root/docker" <<'STUB'
#!/usr/bin/env bash
set -euo pipefail
[[ "$1" == compose && "$2" == -f && "$4" == exec && "$5" == -T && "$6" == db ]]
shift 6
case "$1" in pg_dump|pg_restore|createdb|psql) exec "$@";; *) exit 1;; esac
STUB
chmod 700 "$root/docker"
export PATH="$root:$PATH"
mkdir "$root/backup" "$root/corrupt"
dump=$(bash deploy/backup.sh "$root/backup")
bash deploy/verify-backup.sh "$dump"
bash deploy/restore-disposable.sh "$dump" axonforge_restore_local
[[ "$(psql -X -At -d axonforge_restore_local -c 'SELECT count(*) FROM engineering_records')" == 1 ]]
printf 'x' >> "$dump"
if bash deploy/restore-disposable.sh "$dump" axonforge_restore_rejected; then exit 1; fi
[[ "$(psql -X -At -d axonforge -c "SELECT count(*) FROM pg_database WHERE datname='axonforge_restore_rejected'")" == 0 ]]
psql -X -v ON_ERROR_STOP=1 -d axonforge -c "UPDATE stored_evidence_artifacts SET payload='changed'::bytea"
dump=$(bash deploy/backup.sh "$root/corrupt")
if bash deploy/restore-disposable.sh "$dump" axonforge_restore_corrupt; then exit 1; fi
echo 'PostgreSQL recovery, checksum rejection and retained evidence corruption detection passed.'
