"""Exercise actual recovery helpers with a process fixture, no database access."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

DEPLOY = Path(__file__).resolve().parents[2] / "deploy"
spec = importlib.util.spec_from_file_location("recovery_manifest", DEPLOY / "recovery_manifest.py")
manifest = importlib.util.module_from_spec(spec)
spec.loader.exec_module(manifest)


class RecoveryTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.dest = self.root / "private"
        self.dest.mkdir(mode=0o700)
        self.log = self.root / "calls"
        docker = self.root / "docker"
        docker.write_text('''#!/usr/bin/env python3
import json,os,sys
from pathlib import Path
args=sys.argv[7:]
with open(os.environ["CALLS"],"a") as log: print(" ".join(args),file=log)
def metadata(target):
    ids=json.loads(os.environ["MIGRATIONS"])
    if target != "axonforge" and os.environ.get("CHECK")=="invalid": ids=ids[:-1]
    print(json.dumps(dict(database=target,postgresMajor=16,migrationIds=ids,evidenceValid=True)))
    for table in json.loads(os.environ["TABLES"]):
        scoped=table!="__EFMigrationsHistory"
        digest="a"*64 if scoped else None
        if target!="axonforge" and table=="engineering_records" and os.environ.get("CHECK")=="scope": digest="b"*64
        print(json.dumps(dict(table=table,rows=len(ids) if not scoped else 2,scopeSha256=digest)))
    sys.stdout.flush()
if args[0]=="psql":
    target=args[args.index("-d")+1]
    if "-c" in args:
        print(os.environ.get("PG_MAJOR", "16"))
    elif target=="axonforge":
        for line in sys.stdin:
            if "SELECT pg_export_snapshot();" in line: print("00000001-00000001-1",flush=True)
            if line.startswith("\\\\echo"):
                metadata(target)
                print("AXONFORGE_INVENTORY_END",flush=True)
            if line.startswith("\\\\q"): break
    else:
        sys.stdin.read()
        metadata(target)
elif args[0]=="pg_dump":
    if not any(x.startswith("--snapshot=") for x in args): sys.exit(2)
    if os.environ.get("DUMP_FAIL"): sys.exit(2)
    print("PGDMP fixture",end="")
elif args[:2]==["pg_restore","--list"]:
    sys.exit(0 if b"PGDMP" in sys.stdin.buffer.read() else 2)
elif args[0]=="createdb":
    sys.exit(0 if not os.environ.get("EXISTS") else 1)
elif args[:2]==["pg_restore","--single-transaction"]:
    Path(os.environ["RESTORED"]).write_bytes(sys.stdin.buffer.read())
else: sys.exit(3)
''')
        docker.chmod(0o700)
        self.env = {**os.environ, "PATH": str(self.root) + ":" + os.environ["PATH"],
                    "CALLS": str(self.log), "RESTORED": str(self.root / "restored"), "TMPDIR": str(self.root),
                    "MIGRATIONS": json.dumps(manifest.required_migrations()),
                    "TABLES": json.dumps(sorted(manifest.REQUIRED_TABLES))}
        for key in ("AXONFORGE_BACKUP_SHA256", "AXONFORGE_BACKUP_MANIFEST_SHA256"):
            self.env.pop(key, None)

    def invoke(self, script, *args, fail=False, **settings):
        result = subprocess.run(["bash", DEPLOY / script, *args], env=self.env | settings,
                                capture_output=True, text=True, timeout=15)
        self.assertEqual(result.returncode != 0, fail, result.stderr)
        return result.stdout.strip()

    def backup(self):
        return Path(self.invoke("backup.sh", self.dest))

    def test_backup_and_disposable_restore(self):
        dump = self.backup()
        sidecar = Path(str(dump) + ".sha256")
        inventory = Path(str(dump) + ".manifest.json")
        self.assertEqual(sidecar.read_text(), hashlib.sha256(dump.read_bytes()).hexdigest() + "\n")
        for item in (dump, sidecar, inventory):
            self.assertEqual(item.stat().st_mode & 0o777, 0o600)
        doc = json.loads(inventory.read_text())
        self.assertEqual(doc["migrationIds"], manifest.required_migrations())
        self.assertEqual(doc["tables"]["engineering_records"]["rows"], 2)
        self.invoke("verify-backup.sh", dump)
        receipt = json.loads(self.invoke("restore-disposable.sh", dump, "axonforge_restore_drill",
                        AXONFORGE_BACKUP_MANIFEST_SHA256=manifest.file_digest(inventory)))
        self.assertEqual(receipt["state"], "disposable-restore-verified")
        self.assertTrue(receipt["independentManifestVerified"])
        self.assertEqual(receipt["databaseReadiness"], "verified")
        self.assertEqual(receipt["applicationReadiness"], "not-checked")
        self.assertEqual((self.root / "restored").read_bytes(), dump.read_bytes())
        self.assertIn("--single-transaction --exit-on-error", self.log.read_text())
        self.assertIn("-T template0", self.log.read_text())

    def test_rejects_corruption_missing_digest_and_unsafe_target_before_createdb(self):
        dump = self.backup()
        sidecar = Path(str(dump) + ".sha256")
        original = dump.read_bytes()
        dump.write_bytes(original + b"corrupt")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        # A replacement local archive checksum cannot bypass the original manifest.
        sidecar.write_text(hashlib.sha256(dump.read_bytes()).hexdigest() + "\n")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        dump.write_bytes(original)
        sidecar.write_text(hashlib.sha256(original).hexdigest() + "\n")
        self.invoke("restore-disposable.sh", dump, "axonforge", fail=True)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, AXONFORGE_BACKUP_SHA256="0" * 64)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, AXONFORGE_BACKUP_SHA256="")
        sidecar.write_text("0" * 64 + "\nextra\n")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        sidecar.unlink()
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        self.assertNotIn("createdb", self.log.read_text())
        receipt = json.loads(self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci",
                    AXONFORGE_BACKUP_SHA256=hashlib.sha256(original).hexdigest()))
        self.assertEqual(receipt["state"], "disposable-restore-rehearsed")
        self.assertFalse(receipt["independentManifestVerified"])

    def test_private_files_and_directory_required(self):
        self.dest.chmod(0o755)
        self.invoke("backup.sh", self.dest, fail=True)
        self.dest.chmod(0o700)
        dump = self.backup()
        alias = self.dest / "linked.dump"
        alias.symlink_to(dump)
        self.invoke("verify-backup.sh", alias, fail=True, AXONFORGE_BACKUP_SHA256=hashlib.sha256(dump.read_bytes()).hexdigest())
        dump.chmod(0o644)
        self.invoke("verify-backup.sh", dump, fail=True)
        dump.chmod(0o600)
        inventory = Path(str(dump) + ".manifest.json")
        inventory.chmod(0o644)
        self.invoke("verify-backup.sh", dump, fail=True)
        inventory.chmod(0o600)
        Path(str(dump) + ".sha256").chmod(0o644)
        self.invoke("verify-backup.sh", dump, fail=True)

    def test_existing_target_and_failed_consistency_check_fail_closed(self):
        dump = self.backup()
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, EXISTS="yes")
        self.assertFalse((self.root / "restored").exists())
        for failure in ("invalid", "scope"):
            self.assertEqual("", self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True,
                                             CHECK=failure))
        self.assertNotIn("dropdb", self.log.read_text())
        self.assertFalse(list(self.root.glob("axonforge-restore.*")))

    def test_manifest_guards_before_createdb(self):
        dump = self.backup()
        inventory = Path(str(dump) + ".manifest.json")
        original = inventory.read_text()
        doc = json.loads(original)
        for change in ({"sourceDatabase": "other"}, {"archiveBytes": 1},
                       {"archiveSha256": "a"*64}, {"migrationIds": doc["migrationIds"][:-1]},
                       {"tables": {}}, {"schemaVersion": True}):
            inventory.write_text(json.dumps(doc | change))
            self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        inventory.write_text(original.replace('"schemaVersion": 1', '"schemaVersion": 1, "schemaVersion": 1'))
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        inventory.write_text(original)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, PG_MAJOR="17")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True,
                    AXONFORGE_BACKUP_MANIFEST_SHA256="")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True,
                    AXONFORGE_BACKUP_MANIFEST_SHA256="0"*64)
        inventory.unlink()
        digest = hashlib.sha256(dump.read_bytes()).hexdigest()
        self.invoke("verify-backup.sh", dump, fail=True)
        self.invoke("verify-backup.sh", dump, AXONFORGE_BACKUP_SHA256=digest)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, AXONFORGE_BACKUP_SHA256=digest)
        self.assertNotIn("createdb", self.log.read_text())

    def test_partial_backup_not_published(self):
        self.invoke("backup.sh", self.dest, fail=True, DUMP_FAIL="yes")
        self.assertEqual(list(self.dest.iterdir()), [])


if __name__ == "__main__":
    unittest.main()
