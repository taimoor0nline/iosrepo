"""Validate the composed deployment without any real ticket or service key."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import unittest

DEPLOY = Path(__file__).resolve().parents[2] / "deploy"
ROOT = "/run/axonforge/kerberos"


@unittest.skipUnless(shutil.which("docker"), "Docker Compose CLI required")
class KerberosComposeTests(unittest.TestCase):
    def render(self, integrated=False, kerberos=True, missing=None):
        env = {**os.environ, "AXONFORGE_DB_PASSWORD_FILE": "/fixture/initial",
               "AXONFORGE_REGISTRY_CONNECTION_HOST_FILE": "/fixture/owner",
               "AXONFORGE_RUNTIME_CONNECTION_HOST_FILE": "/fixture/runtime",
               "AXONFORGE_INTEGRATION_CONFIG_DIR": "/fixture/providers",
               "AXONFORGE_WEB_ORIGIN": "https://fixture.invalid"}
        for name in ("db", "api", "migrate"):
            env[f"AXONFORGE_KRB5_{name.upper()}_DIR"] = f"/fixture/{name}"
        if missing:
            env.pop(missing)
        args = ["docker", "compose", "-f", "compose.yaml"]
        if integrated:
            args += ["-f", "compose.integrated.yaml"]
        if kerberos:
            args += ["-f", "compose.kerberos.yaml"]
        result = subprocess.run([*args, "config", "--format", "json"], cwd=DEPLOY,
                                env=env, capture_output=True, text=True, check=True, timeout=15)
        return json.loads(result.stdout)

    def test_client_caches_and_server_key_are_separate_and_read_only(self):
        for integrated in (False, True):
            services = self.render(integrated)["services"]
            for name, service in services.items():
                mounts = [v for v in service.get("volumes", []) if v["target"] == ROOT]
                env = service.get("environment", {})
                if name in ("engine", "web"):
                    self.assertEqual([], mounts)
                    self.assertNotIn("KRB5_CONFIG", env)
                    continue
                self.assertEqual(1, len(mounts))
                self.assertEqual("/fixture/" + name, mounts[0]["source"])
                self.assertTrue(mounts[0]["read_only"])
                self.assertFalse(mounts[0]["bind"].get("create_host_path", False))
                self.assertEqual(ROOT + "/krb5.conf", env["KRB5_CONFIG"])
                if name == "db":
                    self.assertNotIn("KRB5CCNAME", env)
                    for option in ("hba_file", "ident_file", "krb_server_keyfile"):
                        self.assertTrue(any(arg.startswith(option + "=" + ROOT + "/") for arg in service["command"]))
                else:
                    self.assertEqual("kerberos", env["AXONFORGE_REGISTRY_AUTH"])
                    self.assertEqual("FILE:" + ROOT + "/client.ccache", env["KRB5CCNAME"])
            self.assertEqual(services["api"]["image"], services["migrate"]["image"])
            self.assertEqual(integrated, len(services["api"]["volumes"]) == 2)

    def test_no_fallback_to_owner_connection_or_implicit_credential_directories(self):
        for missing in ("AXONFORGE_RUNTIME_CONNECTION_HOST_FILE", "AXONFORGE_KRB5_DB_DIR",
                        "AXONFORGE_KRB5_MIGRATE_DIR", "AXONFORGE_KRB5_API_DIR"):
            with self.subTest(missing=missing), self.assertRaises(subprocess.CalledProcessError):
                self.render(missing=missing)

    def test_standalone_and_integrated_remain_opt_in(self):
        for integrated in (False, True):
            config = self.render(integrated, kerberos=False, missing="AXONFORGE_RUNTIME_CONNECTION_HOST_FILE")
            self.assertNotIn(ROOT, json.dumps(config))
            self.assertNotIn("AXONFORGE_REGISTRY_AUTH", json.dumps(config))
