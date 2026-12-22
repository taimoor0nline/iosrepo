#!/usr/bin/env bash
# Standalone disposable recovery drill when Compose is unavailable. Requires
# PostgreSQL 16+ client and server binaries on PATH, run as an unprivileged account.
set -euo pipefail
umask 077
cd "$(dirname "$0")/../.."
for binary in initdb pg_ctl createdb psql pg_dump pg_restore openssl; do
  command -v "$binary" >/dev/null || { echo "Recovery drill requires $binary on PATH" >&2; exit 2; }
done
root=$(mktemp -d)
export PGHOST=127.0.0.1 PGPORT=${AXONFORGE_TEST_PGPORT:-55462} PGUSER=axonforge
unset PGSERVICE PGSERVICEFILE PGHOSTADDR PGPASSWORD AXONFORGE_BACKUP_SHA256 AXONFORGE_BACKUP_MANIFEST_SHA256
trap 'pg_ctl -D "$root/db" -m fast stop >/dev/null 2>&1 || true; rm -rf -- "$root"' EXIT
openssl rand -hex 32 > "$root/password"
export PGPASSFILE="$root/pgpass"
printf '127.0.0.1:%s:*:axonforge:%s\n' "$PGPORT" "$(<"$root/password")" > "$PGPASSFILE"
initdb -A scram-sha-256 --pwfile="$root/password" -U axonforge -D "$root/db" >/dev/null
pg_ctl -D "$root/db" -l "$root/log" -o "-h 127.0.0.1 -k '' -p $PGPORT" start >/dev/null || { cat "$root/log"; exit 1; }
createdb axonforge
psql -X -v ON_ERROR_STOP=1 -d axonforge <<'SQL'
CREATE TABLE "__EFMigrationsHistory" ("MigrationId" text PRIMARY KEY);
CREATE TABLE workspace_scopes(organization_id int,workspace_id int);
CREATE TABLE actors(organization_id int,workspace_id int);
CREATE TABLE registry_audit_events(organization_id int,workspace_id int);
CREATE TABLE release_smoke(organization_id int,workspace_id int);
INSERT INTO release_smoke VALUES (1,1),(2,2);
INSERT INTO workspace_scopes VALUES (1,1),(2,2);
INSERT INTO actors VALUES (1,1),(2,2);
INSERT INTO registry_audit_events VALUES (1,1),(2,2);
CREATE TABLE engineering_records(organization_id int,workspace_id int,id int,digest text);
CREATE TABLE stored_evidence_artifacts(organization_id int,workspace_id int,record_id int,digest text,payload bytea);
INSERT INTO engineering_records VALUES (1,1,1,encode(sha256('fixture'::bytea),'hex')), (2,2,2,encode(sha256('fixture'::bytea),'hex'));
INSERT INTO stored_evidence_artifacts SELECT organization_id,workspace_id,id,digest,'fixture'::bytea FROM engineering_records;
SQL
PYTHONPATH=deploy python3 - <<'PYTHON' | psql -X -v ON_ERROR_STOP=1 -d axonforge
from recovery_manifest import required_migrations
for migration in required_migrations():
    print(f"""INSERT INTO "__EFMigrationsHistory" VALUES ('{migration}');""")
PYTHON
# Exercise the actual scripts with only the docker-compose transport replaced.
cat > "$root/docker" <<'STUB'
#!/usr/bin/env bash
set -euo pipefail
[[ "$1" == compose && "$2" == -f && "$4" == exec && "$5" == -T && "$6" == db ]]
shift 6
if [[ "$1" == pg_dump && "${AXONFORGE_TEST_DRIFT:-}" == 1 ]]; then
  # Change live counts by scope after inventory but before the dump imports
  # the exported snapshot. The dump and inventory must still match.
  psql -X -v ON_ERROR_STOP=1 -d axonforge -c 'UPDATE release_smoke SET workspace_id=3 WHERE organization_id=2' >&2
fi
case "$1" in pg_dump|pg_restore|createdb|psql) exec "$@";; *) exit 1;; esac
STUB
chmod 700 "$root/docker"
export PATH="$root:$PATH"
mkdir "$root/backup" "$root/corrupt"
dump=$(AXONFORGE_TEST_DRIFT=1 bash deploy/backup.sh "$root/backup")
bash deploy/verify-backup.sh "$dump"
AXONFORGE_BACKUP_MANIFEST_SHA256=$(sha256sum < "$dump.manifest.json" | cut -d' ' -f1) \
  bash deploy/restore-disposable.sh "$dump" axonforge_restore_local > "$root/receipt.json"
python3 - "$root/receipt.json" <<'PYTHON'
import json,sys
with open(sys.argv[1]) as f: receipt=json.load(f)
assert receipt["state"] == "disposable-restore-verified" and receipt["independentManifestVerified"]
assert receipt["applicationReadiness"] == "not-checked"
PYTHON
[[ "$(psql -X -At -d axonforge_restore_local -c 'SELECT count(*) FROM engineering_records')" == 2 ]]
[[ "$(psql -X -At -d axonforge -c 'SELECT workspace_id FROM release_smoke WHERE organization_id=2')" == 3 ]]
[[ "$(psql -X -At -d axonforge_restore_local -c 'SELECT workspace_id FROM release_smoke WHERE organization_id=2')" == 2 ]]
# A forged local manifest with unchanged archive cannot pass restored scope checks.
cp "$dump.manifest.json" "$root/manifest-original"
python3 - "$dump.manifest.json" <<'PYTHON'
import json,sys
path=sys.argv[1]
with open(path) as f: doc=json.load(f)
doc["tables"]["engineering_records"]["scopeSha256"]="0"*64
with open(path,"w") as f: json.dump(doc,f)
PYTHON
if bash deploy/restore-disposable.sh "$dump" axonforge_restore_wrong_scope; then exit 1; fi
mv "$root/manifest-original" "$dump.manifest.json"
printf 'x' >> "$dump"
if bash deploy/restore-disposable.sh "$dump" axonforge_restore_rejected; then exit 1; fi
[[ "$(psql -X -At -d axonforge -c "SELECT count(*) FROM pg_database WHERE datname='axonforge_restore_rejected'")" == 0 ]]
psql -X -v ON_ERROR_STOP=1 -d axonforge -c "UPDATE stored_evidence_artifacts SET payload='changed'::bytea"
if bash deploy/backup.sh "$root/corrupt"; then exit 1; fi
[[ -z "$(ls -A "$root/corrupt")" ]]
echo 'PostgreSQL manifest-bound recovery, scope drift, checksum rejection and source evidence corruption detection passed.'
