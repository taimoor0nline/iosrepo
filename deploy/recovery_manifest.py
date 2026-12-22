"""Inventory and compare an AxonForge database within a consistent PostgreSQL snapshot."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys

DEPLOY = Path(__file__).resolve().parent
MIGRATIONS = DEPLOY.parent / "src/Robotics.Infrastructure/Persistence/Migrations"
SOURCE = "axonforge"
REQUIRED_TABLES = {"__EFMigrationsHistory", "workspace_scopes", "actors", "engineering_records",
                   "stored_evidence_artifacts", "registry_audit_events"}
DIGEST = re.compile(r"[0-9a-f]{64}")
INVENTORY = r"""
SET LOCAL search_path = pg_catalog, public;
SELECT json_build_object('database',current_database(),'postgresMajor',
  current_setting('server_version_num')::int / 10000,'migrationIds',
  (SELECT json_agg("MigrationId" ORDER BY "MigrationId") FROM public."__EFMigrationsHistory"),
  'evidenceValid',NOT EXISTS (
    SELECT 1 FROM public.stored_evidence_artifacts a LEFT JOIN public.engineering_records e
      ON (e.organization_id,e.workspace_id,e.id)=(a.organization_id,a.workspace_id,a.record_id)
    WHERE e.id IS NULL OR a.digest IS NULL OR e.digest IS DISTINCT FROM a.digest
      OR encode(sha256(a.payload),'hex') IS DISTINCT FROM a.digest));
-- Hash per-workspace counts without exposing customer IDs. Generate SQL only
-- from quoted system-catalog identifiers; each query uses the exported snapshot.
SELECT CASE WHEN EXISTS (
  SELECT 1 FROM pg_attribute WHERE attrelid=c.oid AND attname='organization_id' AND NOT attisdropped)
  AND EXISTS (
  SELECT 1 FROM pg_attribute WHERE attrelid=c.oid AND attname='workspace_id' AND NOT attisdropped)
  THEN format(
    'SELECT json_build_object(''table'',%L,''rows'',coalesce(sum(n),0),''scopeSha256'',
      encode(sha256(convert_to(coalesce(string_agg(json_build_array(o,w,n)::text,E''\\n''
      ORDER BY o,w),''''),''UTF8'')),''hex'')) FROM
      (SELECT organization_id::text o,workspace_id::text w,count(*) n FROM public.%I GROUP BY 1,2) s',
    c.relname,c.relname)
  ELSE format('SELECT json_build_object(''table'',%L,''rows'',count(*),''scopeSha256'',NULL) FROM public.%I',
    c.relname,c.relname) END
FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname='public' AND c.relkind IN ('r','p') ORDER BY c.relname
\gexec
"""


def required_migrations():
    ids = sorted(m for file in MIGRATIONS.glob("*.cs")
                 for m in re.findall(r'\[Migration\("([0-9]{14}_[A-Za-z0-9]+)"\)\]', file.read_text()))
    if not ids or len(ids) != len(set(ids)):
        raise ValueError("Missing or duplicate checked-in migration IDs")
    return ids


def compose(*args):
    return ["docker", "compose", "-f", str(DEPLOY / "compose.yaml"), "exec", "-T", "db", *args]


def psql(database, *args):
    return compose("psql", "-X", "-qAt", "-w", "-v", "ON_ERROR_STOP=1", "-U", SOURCE, "-d", database, *args)


def file_digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def unique_object(pairs):
    obj = dict(pairs)
    if len(obj) != len(pairs):
        raise ValueError("Duplicate manifest key")
    return obj


def read_json(path):
    with path.open("rb") as stream:
        data = stream.read(1024 * 1024 + 1)
    if len(data) > 1024 * 1024:
        raise ValueError("Oversized manifest")
    return json.loads(data, object_pairs_hook=unique_object)


def json_line(line):
    return json.loads(line, object_pairs_hook=unique_object)


def inspect_lines(lines, database):
    meta = json_line(next(lines))
    if (set(meta) != {"database", "postgresMajor", "migrationIds", "evidenceValid"}
            or meta["database"] != database or type(meta["postgresMajor"]) is not int
            or meta["postgresMajor"] < 16 or meta["migrationIds"] != required_migrations()
            or meta["evidenceValid"] is not True):
        raise ValueError("Database identity, version, migration or evidence check failed")
    rows = {}
    for line in lines:
        item = json_line(line)
        if set(item) != {"table", "rows", "scopeSha256"} or item["table"] in rows:
            raise ValueError("Duplicate or malformed inventory")
        rows[item.pop("table")] = item
    validate_inventory(rows)
    return {"postgresMajor": meta["postgresMajor"], "migrationIds": meta["migrationIds"], "tables": rows}


def validate_inventory(rows):
    if not isinstance(rows, dict) or not REQUIRED_TABLES <= set(rows):
        raise ValueError("Required public tables missing")
    for table, item in rows.items():
        if (not isinstance(table, str) or not table or len(table) > 63
                or not isinstance(item, dict) or set(item) != {"rows", "scopeSha256"}
                or type(item["rows"]) is not int or item["rows"] < 0
                or (item["scopeSha256"] is not None and
                    (not isinstance(item["scopeSha256"], str) or not DIGEST.fullmatch(item["scopeSha256"])))):
            raise ValueError("Invalid table inventory")
    if rows["__EFMigrationsHistory"]["rows"] != len(required_migrations()):
        raise ValueError("Migration inventory differs")
    for table in REQUIRED_TABLES - {"__EFMigrationsHistory"}:
        if rows[table]["scopeSha256"] is None:
            raise ValueError("Required scoped inventory missing")


def backup(archive, manifest):
    # Keep a read-only repeatable-read transaction open until pg_dump has
    # imported its snapshot. Manifest counts and archive must describe the
    # same data even if legitimate API writes happen during backup.
    with subprocess.Popen(psql(SOURCE), stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          stderr=subprocess.DEVNULL, text=True) as session:
        try:
            session.stdin.write("BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;\nSELECT pg_export_snapshot();\n")
            session.stdin.flush()
            snapshot = session.stdout.readline().strip()
            if not re.fullmatch(r"[0-9A-Fa-f]+-[0-9A-Fa-f]+-[0-9]+", snapshot):
                raise ValueError("Cannot export PostgreSQL snapshot")
            session.stdin.write(INVENTORY + "\n\\echo AXONFORGE_INVENTORY_END\n")
            session.stdin.flush()

            def lines():
                for line in session.stdout:
                    if line.rstrip() == "AXONFORGE_INVENTORY_END":
                        return
                    yield line
                raise ValueError("Incomplete source inventory")

            inventory = inspect_lines(lines(), SOURCE)
            with archive.open("wb") as out:
                subprocess.run(compose("pg_dump", "-w", "-U", SOURCE, "-d", SOURCE, "-Fc",
                                       "--snapshot=" + snapshot), stdout=out, check=True)
            session.stdin.write("ROLLBACK;\n\\q\n")
            session.stdin.flush()
            if session.wait() != 0:
                raise ValueError("Source transaction failed")
        finally:
            if session.poll() is None:
                session.kill()
    if archive.stat().st_size <= 0:
        raise ValueError("Empty archive")
    manifest.write_text(json.dumps({"schemaVersion": 1, "sourceDatabase": SOURCE,
        "createdAt": datetime.now(timezone.utc).isoformat(), "archiveBytes": archive.stat().st_size,
        "archiveSha256": file_digest(archive), **inventory}, indent=2, sort_keys=True) + "\n")


def verify(archive, manifest):
    doc = read_json(manifest)
    if (not isinstance(doc, dict) or set(doc) != {"schemaVersion", "sourceDatabase", "createdAt",
            "archiveBytes", "archiveSha256", "postgresMajor", "migrationIds", "tables"}
            or type(doc["schemaVersion"]) is not int or doc["schemaVersion"] != 1
            or doc["sourceDatabase"] != SOURCE or type(doc["postgresMajor"]) is not int
            or doc["postgresMajor"] < 16 or type(doc["archiveBytes"]) is not int
            or doc["archiveBytes"] != archive.stat().st_size
            or doc["archiveSha256"] != file_digest(archive)
            or doc["migrationIds"] != required_migrations()
            or datetime.fromisoformat(doc["createdAt"]).utcoffset() is None):
        raise ValueError("Backup manifest does not match archive or release")
    validate_inventory(doc["tables"])
    # An independently retained digest binds both data and source inventory.
    digest = file_digest(manifest)
    if "AXONFORGE_BACKUP_MANIFEST_SHA256" in os.environ and os.environ["AXONFORGE_BACKUP_MANIFEST_SHA256"] != digest:
        raise ValueError("Trusted manifest digest differs")
    return doc


def target_major():
    raw = subprocess.check_output(psql("postgres", "-c",
        "SELECT current_setting('server_version_num')::int / 10000;"), text=True)
    return int(raw.strip())


def inspect(database):
    result = subprocess.run(psql(database), input="BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;\n"
                            + INVENTORY + "\nROLLBACK;\n", capture_output=True, check=True, text=True)
    return inspect_lines(iter(result.stdout.splitlines()), database)


def compare(archive, manifest, target):
    doc = verify(archive, manifest)
    current = inspect(target)
    if current != {key: doc[key] for key in ("postgresMajor", "migrationIds", "tables")}:
        raise ValueError("Restored inventory differs from backup source")
    independent = "AXONFORGE_BACKUP_MANIFEST_SHA256" in os.environ
    return {"schemaVersion": 1, "state": ("disposable-restore-verified" if independent
                                          else "disposable-restore-rehearsed"),
            "restoredAt": datetime.now(timezone.utc).isoformat(), "targetDatabase": target,
            "archiveSha256": doc["archiveSha256"], "manifestSha256": file_digest(manifest),
            "independentManifestVerified": independent,
            "postgresMajor": current["postgresMajor"], "migrationIds": current["migrationIds"],
            "tablesChecked": len(current["tables"]), "scopedTablesChecked": sum(
                table["scopeSha256"] is not None for table in current["tables"].values()),
            "evidenceIntegrity": "verified", "databaseReadiness": "verified",
            "applicationReadiness": "not-checked", "productionRelease": "requires-independent-approval"}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=("backup", "verify", "preflight", "compare"))
    parser.add_argument("archive", type=Path)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("target", nargs="?")
    args = parser.parse_args()
    try:
        if args.operation == "backup":
            backup(args.archive, args.manifest)
        else:
            doc = verify(args.archive, args.manifest)
            if args.operation == "preflight" and target_major() != doc["postgresMajor"]:
                raise ValueError("Target PostgreSQL major version differs")
            if args.operation == "compare":
                print(json.dumps(compare(args.archive, args.manifest, args.target), indent=2))
        return 0
    except (ValueError, KeyError, TypeError, AttributeError, StopIteration, OSError, subprocess.SubprocessError):
        print("Recovery manifest, release compatibility or database consistency check failed.", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
