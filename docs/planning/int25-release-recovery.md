# INT-25 deployment and recovery checks

Use a trusted Linux operator host with Bash, GNU coreutils, Python 3 and Docker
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
denial and login security headers. Output omits tokens, configuration, logs and
host paths. Neither image IDs nor files stored alongside the release prove
authenticity. Establish trust in expected reports and image provenance independently.
For applicable providers use the existing [staging preflight](qa01-qa05-acceptance.md)
and perform SSO, usage reconciliation and billing checks separately. CorePlatform
retains ownership of entitlements and billing.

## Backup and recovery

```bash
dump=$(bash deploy/backup.sh /private/backups)
bash deploy/verify-backup.sh "$dump"
# Compare with an independently retained SHA-256 digest when available.
AXONFORGE_BACKUP_SHA256="$(cat /separate/trusted-digest)" \
  bash deploy/restore-disposable.sh "$dump" axonforge_restore_rehearsal
```

Each archive has a private companion file named `<dump>.sha256`. Retain both
in approved encrypted storage and record the expected digest independently.
Checksums detect accidental damage. An attacker able to replace both files
could also replace the checksum. Restore only trusted AxonForge archives.
For legacy dumps without a sidecar the independently recorded digest is required.
Never calculate a missing trusted value from an unverified archive.

Use an absolute, owner-only directory and private files. Set `TMPDIR` to an
approved encrypted location with room for the entire archive. The restore
verifies the snapshot checksum and archive listing before creating a fresh
`axonforge_restore_*` database. Restoration uses one transaction and then checks
migration history plus every retained evidence digest against payload and record.
The consistency query expects a schema with stored evidence support. Any failure
is a blocked drill. An existing target is never overwritten or dropped. If
restoration or validation fails after creation, quarantine the disposable database
for operator inspection and cleanup. Independently check application access,
business data and recovery objectives before promotion. Keep configuration,
private keys, artifacts and local edge state under their own recovery policies.

## Local verification

```bash
python3 -m unittest discover -s tests/deploy -p 'test_recovery.py'
python3 -m unittest discover -s tests/deploy -p 'test_check_release.py'
# Optional isolated drill with PostgreSQL 16 binaries on PATH and OpenSSL
bash tests/deploy/postgres-recovery.sh
```

The PostgreSQL drill uses a fresh local cluster with test tables. The existing
Compose smoke exercises the actual migrated schema and both deployment modes.
Neither fixture establishes customer restore objectives, operating-system code
signing, billing reconciliation, site acceptance or production authorization.
