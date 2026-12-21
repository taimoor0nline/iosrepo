"""Exercise recovery guards with a process fixture. No production database access."""
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

DEPLOY = Path(__file__).resolve().parents[2] / "deploy"


class RecoveryTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.dest = self.root / "private"
        self.dest.mkdir(mode=0o700)
        self.log = self.root / "calls"
        docker = self.root / "docker"
        docker.write_text('''#!/usr/bin/env bash
set -eu
echo "$*" >> "$CALLS"
case "$*" in
  *pg_dump*) printf 'PGDMP fixture' ;;
  *'pg_restore --list'*) grep -q 'PGDMP' ;;
  *createdb*) test -z "${EXISTS:-}" ;;
  *'pg_restore --single-transaction'*) cat > "$RESTORED" ;;
  *psql*) echo "${CHECK:-verified}" ;;
  *) exit 3 ;;
esac
''')
        docker.chmod(0o700)
        self.env = {**os.environ, "PATH": str(self.root) + ":" + os.environ["PATH"],
                    "CALLS": str(self.log), "RESTORED": str(self.root / "restored"), "TMPDIR": str(self.root)}
        self.env.pop("AXONFORGE_BACKUP_SHA256", None)

    def invoke(self, script, *args, fail=False, **settings):
        result = subprocess.run(["bash", DEPLOY / script, *args], env=self.env | settings,
                                capture_output=True, text=True, timeout=10)
        self.assertEqual(result.returncode != 0, fail, result.stderr)
        return result.stdout.strip()

    def backup(self):
        return Path(self.invoke("backup.sh", self.dest))

    def test_backup_and_disposable_restore(self):
        dump = self.backup()
        sidecar = Path(str(dump) + ".sha256")
        self.assertEqual(sidecar.read_text(), hashlib.sha256(dump.read_bytes()).hexdigest() + "\n")
        for item in (dump, sidecar):
            self.assertEqual(item.stat().st_mode & 0o777, 0o600)
        self.invoke("verify-backup.sh", dump)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_drill")
        self.assertEqual((self.root / "restored").read_bytes(), dump.read_bytes())
        self.assertIn("--single-transaction --exit-on-error", self.log.read_text())
        self.assertIn("stored_evidence_artifacts", self.log.read_text())

    def test_rejects_corruption_missing_digest_and_unsafe_target_before_createdb(self):
        dump = self.backup()
        sidecar = Path(str(dump) + ".sha256")
        original = dump.read_bytes()
        dump.write_bytes(original + b"corrupt")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        dump.write_bytes(original)
        self.invoke("restore-disposable.sh", dump, "axonforge", fail=True)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, AXONFORGE_BACKUP_SHA256="0" * 64)
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, AXONFORGE_BACKUP_SHA256="")
        sidecar.write_text("0" * 64 + "\nextra\n")
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        sidecar.unlink()
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True)
        self.assertNotIn("createdb", self.log.read_text())
        # A legacy backup needs an independently retained digest.
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci",
                    AXONFORGE_BACKUP_SHA256=hashlib.sha256(original).hexdigest())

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
        Path(str(dump) + ".sha256").chmod(0o644)
        self.invoke("verify-backup.sh", dump, fail=True)

    def test_existing_target_and_failed_consistency_check_fail_closed(self):
        dump = self.backup()
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, EXISTS="yes")
        self.assertFalse((self.root / "restored").exists())
        self.invoke("restore-disposable.sh", dump, "axonforge_restore_ci", fail=True, CHECK="invalid")
        self.assertNotIn("dropdb", self.log.read_text())
        self.assertFalse(list(self.root.glob("axonforge-restore.*")))
