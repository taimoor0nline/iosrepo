# INT-25 deployment and recovery checks

Use a trusted Linux operator host with Bash, GNU coreutils, Python 3.11+ and Docker
Compose. Set the same environment variables and Compose project name as the
deployment. The checks target the repository's single-instance topology.

## Separate the API and migration logins

For production, keep the owner connection in `AXONFORGE_REGISTRY_CONNECTION_HOST_FILE`
for the migration job. Set `AXONFORGE_RUNTIME_CONNECTION_HOST_FILE` to an independent
private Npgsql connection file for the `axonforge_runtime` login. The default
profile falls back to the owner connection if the runtime file variable is
absent or empty. The [Kerberos overlay](../deployment/kerberos.md) requires
a separate runtime file and rejects privileged runtime logins.

1. With the API stopped, migrate the dedicated AxonForge database as its owner.
   On a new Compose host, start the database and migration job first. Wait for
   successful migration before applying grants.
2. Have the database administrator provision a dedicated `axonforge_runtime`
   LOGIN with a protected password, no memberships, database ownership, schema
   creation or administrative flags. Never place its password in command arguments.
3. As schema owner, run the grants after migration. This script uses an explicit
   list of application tables, grants read access to migration history and denies
   installation when existing audit or evidence permissions are excessive.
   Review new tables and reapply grants on upgrades and disposable restores.

```bash
docker compose -f deploy/compose.yaml exec -T db psql -X -v ON_ERROR_STOP=1 \
  -U axonforge -d axonforge < deploy/runtime-grants.sql
```

4. Recreate the API with the runtime file variable set and check readiness,
   authentication and scoped operations. Preserve credentials separately from
   database backups. Runtime privileges still permit authorized application
   writes and do not replace tenant authorization or external database controls.

## Before and after a rollout

1. Retain the previous signed image set, configuration, secret references,
   compatible schema/version and operational approvals separately. Record the
   running host report to a new private file. Use `--mode integrated` for the
   integration overlay, otherwise `--mode standalone`.
2. Back up the database and rehearse the restore in an isolated environment.
3. After deploying reviewed images, check the running host against a trusted
   report for the approved image set. To verify a rollback, compare against
   the previous host report. A successful check confirms the observed images
   and runtime checks only. The command never switches images, migrates the
   database, promotes a restore or grants release approval.

```bash
umask 077
python3 deploy/check_release.py --mode standalone > /private/before-rollout.json
python3 deploy/check_release.py --mode standalone --expect /private/approved-images.json
```

Checks cover Compose configuration, single running instances, migration exit
and API image match, image IDs, port isolation, project and network membership,
private database and engine networks, database health, service identities,
capability and privilege restrictions, engine filesystem mode, the API's exclusive
read-only integration directory in
integrated mode, loopback API liveness and database readiness, anonymous identity
denial and login security headers. The receipt also checks the registry database name, PostgreSQL major version and
exact release migration IDs, and records database and application readiness. Version 2
expected receipts additionally compare the database metadata. Existing version 1 receipts
remain image-only expectations. Output omits tokens, configuration, logs and host paths. Neither image IDs nor files stored alongside the release prove
authenticity. Establish trust in expected reports and image provenance independently.
For applicable providers use the existing [staging preflight](qa01-qa05-acceptance.md)
and perform SSO, usage reconciliation and billing checks separately. CorePlatform
retains ownership of entitlements and billing.

## Backup and recovery

The INT-42 recovery gate extends the original INT-25 procedure. Use a checked-out
release matching the intended database schema, and explicitly select an isolated
Compose recovery project/host. A new named disposable database is created, never
a replacement for the live database.

```bash
dump=$(bash deploy/backup.sh /private/backups)
bash deploy/verify-backup.sh "$dump"
# Independently retain both digests in approved, separate storage at backup time.
# Use the retained values, not values calculated from a received archive.
AXONFORGE_BACKUP_SHA256="$(cat /separate/trusted-dump-digest)" \
AXONFORGE_BACKUP_MANIFEST_SHA256="$(cat /separate/trusted-manifest-digest)" \
  bash deploy/restore-disposable.sh "$dump" axonforge_restore_rehearsal \
  > /private/recovery-receipt.json
```

Keep the archive, `<dump>.sha256` and `<dump>.manifest.json` together in
approved encrypted storage. The manifest records the source database, creation
time, archive length and SHA-256, PostgreSQL major version, exact checked-in
migration IDs, public table row counts and hashes of per-workspace row counts.
The inventory and dump use one exported read-only repeatable-read snapshot:
concurrent writes after that snapshot cannot change the counts in the manifest.
Inventory scans may be expensive; measure source load and coordinate schema
migrations and backup scheduling. Publish the archive last; an interrupted
operation can leave orphan companion files but not a successfully published
incomplete archive.

Hashes detect damage and mismatch, not authorship. A party controlling the
archive and its adjacent files can replace them together. Verify independently
retained digests before trusting the content, and restore only authorized
AxonForge archives. A legacy dump without a manifest can still be checked for
its independently retained archive digest and listing, but cannot pass the
manifest-bound restoration gate. Do not manufacture a manifest from an
unverified old archive; rehearse historical recovery under the separately
reviewed historical recovery procedure with matching tools.

Use an absolute, owner-only directory and private files. Set `TMPDIR` to an
approved encrypted location with room for the entire archive. Verification
requires the exact release migration set and matching target PostgreSQL major.
The restore copies the archive and manifest to private snapshots, validates
them before database creation, and creates a new `axonforge_restore_*` database
from pristine `template0`. It uses one restore transaction and then checks the
exact migrations, restored table counts and scope-count hashes, and every retained
evidence digest against its payload and scoped record. A missing or altered
table, row count or workspace distribution blocks acceptance. Source evidence
corruption blocks backup publication. Non-public database objects, full row-by-row
business equality and external files/credentials are not independently verified
by the inventory; the trusted dump digest and operator checks remain necessary.

Only successful validation emits a JSON receipt with archive and manifest
digests, target name, migration IDs, PostgreSQL major, number of tables checked,
evidence integrity and database readiness. `independentManifestVerified` indicates
whether the caller supplied a matching externally retained manifest digest;
adjacent files alone are not proof of trusted provenance. The receipt state is
`disposable-restore-verified` only when that independently retained manifest
digest matches, and otherwise `disposable-restore-rehearsed` even when all local
inventory checks pass. Application readiness
for the restored database is explicitly not checked. An existing target is never
overwritten or dropped. If restoration or validation fails after creation,
quarantine the disposable database for operator inspection/cleanup. No script
promotes, migrates, drops, or repoints the production database.

Separately reapply and verify runtime grants on the isolated recovery database,
start the matching application against that target with isolated configuration
and credentials, verify health, access boundaries, business records, recovery
objectives, and record the reviewed release report using `check_release.py` for
the matching standard topology. That release check probes the standard
`axonforge` database and does not falsely claim the disposable restore passed
application readiness. Keep configuration, private keys, artifacts and local edge
state under their own recovery policies.

## Local verification

```bash
python3 -m unittest discover -s tests/deploy -p 'test_recovery.py'
python3 -m unittest discover -s tests/deploy -p 'test_check_release.py'
# Optional isolated drill with PostgreSQL 16+ client/server binaries on PATH and OpenSSL
bash tests/deploy/postgres-recovery.sh
```

The PostgreSQL drill uses a fresh local cluster with deliberately small scoped test tables and release migration identifiers. The existing
Compose smoke exercises the actual migrated schema and both deployment modes.
Neither fixture establishes customer restore objectives, operating-system code
signing, billing reconciliation, site acceptance or production authorization.
