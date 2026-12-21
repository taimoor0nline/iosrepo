"""Render both deployment profiles using Docker Compose, without a running daemon."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import unittest


DEPLOY = Path(__file__).resolve().parents[2] / "deploy"


@unittest.skipUnless(shutil.which("docker"), "Docker Compose CLI required")
class ComposeImageTests(unittest.TestCase):
    def test_migration_uses_the_same_local_image_built_once_by_api(self):
        env = {
            **os.environ,
            "AXONFORGE_DB_PASSWORD_FILE": "/fixture/db-password",
            "AXONFORGE_REGISTRY_CONNECTION_HOST_FILE": "/fixture/owner",
            "AXONFORGE_RUNTIME_CONNECTION_HOST_FILE": "/fixture/runtime",
            "AXONFORGE_INTEGRATION_CONFIG_DIR": "/fixture/integrations",
            "AXONFORGE_WEB_ORIGIN": "https://fixture.invalid",
        }
        for integrated in (False, True):
            with self.subTest(integrated=integrated):
                args = ["docker", "compose", "-f", "compose.yaml"]
                if integrated:
                    args += ["-f", "compose.integrated.yaml"]
                config = subprocess.run(
                    [*args, "config", "--format", "json"], cwd=DEPLOY, env=env,
                    capture_output=True, text=True, check=True, timeout=15,
                )
                services = json.loads(config.stdout)["services"]
                api, migrate = services["api"], services["migrate"]
                self.assertEqual(api["image"], migrate["image"])
                builders = [name for name, service in services.items()
                            if service.get("image") == api["image"] and "build" in service]
                self.assertEqual(["api"], builders)
                self.assertEqual("never", migrate["pull_policy"])
                self.assertEqual(["--migrate"], migrate["command"])
                self.assertEqual("service_completed_successfully", api["depends_on"]["migrate"]["condition"])
