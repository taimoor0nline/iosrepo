import importlib.util
import subprocess
import sys
from pathlib import Path
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "deploy"))

spec = importlib.util.spec_from_file_location("check_release", Path(__file__).resolve().parents[2] / "deploy/check_release.py")
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)


def fixture():
    rows = {}
    for i, service in enumerate(release.SERVICES):
        rows[service] = {
            "status": "exited" if service == "migrate" else "running",
            "exitCode": 0, "image": "sha256:" + str(i if service != "migrate" else release.SERVICES.index("api")) * 64,
            "ports": {}, "user": "app", "capDrop": ["ALL"], "readOnly": service == "engine",
            "mounts": dict(release.BASE_MOUNTS[service]), "network": "private", "privileged": False, "health": "healthy",
            "service": service, "project": "fixture", "security": ["no-new-privileges:true"],
            "capAdd": None, "networks": {}
        }
    for service, roles in {"db":["registry"], "web":["application"], "engine":["engine"],
                           "api":["registry","application","engine"]}.items():
        rows[service]["networks"]={role:role for role in roles}
    for service, port, host_port in (("api", "8080", "5080"), ("web", "3000", "3000")):
        rows[service]["ports"] = {port + "/tcp": [{"HostIp": "127.0.0.1", "HostPort": host_port}]}
    return rows


def database_fixture():
    return {"database": "axonforge", "postgresMajor": 16, "migrationIds": release.required_migrations()}


class DeployTests(unittest.TestCase):
    def test_integrated_and_standalone_modes(self):
        services = fixture()
        images = release.check_services(services, "standalone")
        self.assertEqual(set(images), set(services))
        with self.assertRaises(ValueError):
            release.check_services(services, "integrated")
        services["api"]["mounts"][release.INTEGRATIONS] = False
        self.assertEqual(images, release.check_services(services, "integrated"))
        with self.assertRaises(ValueError):
            release.check_services(services, "standalone")
        services["api"]["mounts"][release.INTEGRATIONS] = True
        with self.assertRaises(ValueError):
            release.check_services(services, "integrated")

    def test_kerberos_mounts_and_receipts_cannot_be_confused_with_default_profile(self):
        rows = fixture()
        path = "/run/axonforge/kerberos"
        for name in ("db", "migrate", "api"):
            rows[name]["mounts"][path] = False
        with patch.object(release, "inspect_services", return_value=rows), patch.object(release, "check_http"), patch.object(release, "check_database", return_value=database_fixture()):
            receipt = release.check("standalone", None, kerberos=True)
            self.assertTrue(receipt["kerberos"])
            with self.assertRaises(ValueError):
                release.check("standalone", None)
            with self.assertRaises(ValueError):
                release.check("standalone", receipt | {"kerberos": False}, kerberos=True)
            for name in release.SERVICES:
                old = rows[name]["mounts"]
                rows[name]["mounts"] = old | {path: name in ("db", "migrate", "api")}
                with self.subTest(service=name), self.assertRaises(ValueError):
                    release.check("standalone", receipt, kerberos=True)
                rows[name]["mounts"] = old
            rows["api"]["mounts"] = {}
            with self.assertRaises(ValueError):
                release.check("standalone", receipt, kerberos=True)

    def test_extra_mounts_and_writable_registry_secrets_are_rejected(self):
        for service, path, writable in (("api", "/var/run/docker.sock", False),
                                        ("web", "/app", False),
                                        ("engine", "/run/secrets/extra", False),
                                        ("api", "/run/secrets/runtime_registry_connection", True),
                                        ("migrate", "/run/secrets/registry_connection", True),
                                        ("db", "/run/secrets/db_password", True)):
            rows = fixture()
            rows[service]["mounts"][path] = writable
            with self.subTest(service=service, path=path), self.assertRaises(ValueError):
                release.check_services(rows, "standalone")

    def test_required_mounts_cannot_be_missing(self):
        for service in ("api", "migrate", "db"):
            rows = fixture()
            rows[service]["mounts"] = {}
            with self.subTest(service=service), self.assertRaises(ValueError):
                release.check_services(rows, "standalone")

    def test_runtime_drift_rejected(self):
        for service, change in (("migrate", {"exitCode": 2}), ("engine", {"readOnly": False}),
                                ("migrate", {"mounts": {release.INTEGRATIONS: False}}),
                                ("db", {"health": "unhealthy"}), ("web", {"security": []}),
                                ("web", {"capAdd": ["NET_ADMIN"]}), ("api", {"project": "another"}),
                                ("web", {"networks":{"application":"application","registry":"registry"}}),
                                ("engine", {"networks":{"engine":"different"}}),
                                ("api", {"ports": {}}), ("web", {"privileged": True}), ("api", {"user": "0:0"}),
                                ("engine", {"network": "host"}), ("web", {"capDrop": []}),
                                ("db", {"ports": {"5432/tcp": [{"HostIp": "0.0.0.0"}]}}),
                                ("api", {"image": "sha256:" + "f" * 64}), ("web", {"status": "restarting"})):
            services = fixture()
            services[service].update(change)
            with self.subTest(service=service, change=change), self.assertRaises(ValueError):
                release.check_services(services, "standalone")

    def test_network_membership_uses_local_compose_project_and_internal_flags(self):
        network_id="a"*64
        for role, internal, project in [("registry",True,"fixture"),("engine",True,"fixture"),
                                        ("application",False,"fixture")]:
            for name, private, owner in [(role,internal,project),(role,not internal,project),
                                         (role,internal,"other"),("unexpected",internal,project)]:
                row={"networks":{"real-net":network_id,"_":None},"project":"fixture"}
                info={"role":name,"internal":private,"project":owner}
                with patch.object(release, "docker", return_value=release.json.dumps(info)):
                    if info=={"role":role,"internal":internal,"project":project}:
                        self.assertEqual({role:network_id},release.identify_networks(row,{}))
                    else:
                        with self.assertRaises(ValueError):release.identify_networks(row,{})

    def test_replay_checks_image_and_mode(self):
        rows = fixture()
        with patch.object(release, "inspect_services", return_value=rows), patch.object(release, "check_http"), patch.object(release, "check_database", return_value=database_fixture()):
            expected = release.check("standalone", None)
            matched = release.check("standalone", expected)
            self.assertEqual(expected["images"], matched["images"])
            self.assertTrue(matched["comparedWithExpectedDatabase"])
            legacy = release.check("standalone", expected | {"schemaVersion": 1})
            self.assertFalse(legacy["comparedWithExpectedDatabase"])
            self.assertEqual("requires-independent-approval", expected["productionRelease"])
            for key, value in [("mode", "integrated"), ("images", {}), ("state", "blocked")]:
                with self.assertRaises(ValueError):
                    release.check("standalone", expected | {key: value})
            for wrong in ({"database": "other"}, {"postgresMajor": 17}, {"migrationIds": []}):
                with self.assertRaises(ValueError):
                    release.check("standalone", expected | {"database": database_fixture() | wrong})
            self.assertEqual("verified", expected["databaseReadiness"])
            self.assertTrue(expected["comparedWithExpectedDatabase"] is False)
            rows["web"]["image"] = "sha256:" + "e" * 64
            with self.assertRaises(ValueError):
                release.check("standalone", expected)

    def test_exact_registry_release_schema_required(self):
        row = database_fixture()
        for candidate in (row, row | {"database":"wrong"}, row | {"postgresMajor": 15},
                          row | {"migrationIds": row["migrationIds"][:-1]},
                          row | {"migrationIds": row["migrationIds"] + ["20270101000000_Future"]}):
            with patch.object(release, "docker", return_value=release.json.dumps(candidate)) as docker:
                if candidate == row:
                    self.assertEqual(row, release.check_database("standalone"))
                    self.assertIn("-X", docker.call_args.args)
                else:
                    with self.assertRaises(ValueError):
                        release.check_database("standalone")

    def test_http_health_redirect_and_wrong_status_rejected(self):
        with patch.object(release, "get_local") as get:
            get.side_effect = [(200, {"cache-control": "no-store", "x-content-type-options": "nosniff",
                                      "content-security-policy": "frame-ancestors 'none'"}, b'{"status":"live"}'),
                               (503, {}, b'{"status":"ready"}')]
            with self.assertRaises(ValueError):
                release.check_http()
            get.side_effect = [(302, {}, b"")]
            with self.assertRaises(ValueError):
                release.check_http()

    def test_http_requires_anonymous_denial_and_secure_login(self):
        headers = {"cache-control": "no-store", "x-content-type-options": "nosniff",
                   "content-security-policy": "frame-ancestors 'none'"}
        health = [(200, headers, b'{"status":"live"}'), (200, headers, b'{"status":"ready"}')]
        login = {"strict-transport-security": "max-age=31536000", "content-security-policy": "script-src 'nonce-abc'"}
        with patch.object(release, "get_local") as get:
            get.side_effect = health + [(401, {}, b""), (200, login, b"")]
            release.check_http()
            for code, web in [(200, login), (401, {}), (401, {"strict-transport-security": "max-age=31536000"}),
                              (401,login | {"strict-transport-security":"max-age=0"}),
                              (401,login | {"content-security-policy":"style-src 'nonce-abc'"})]:
                get.side_effect = health + [(code, {}, b""), (200, web, b"")]
                with self.assertRaises(ValueError):
                    release.check_http()

    def test_docker_error_is_sanitized(self):
        with patch.object(release.subprocess, "run", side_effect=subprocess.CalledProcessError(1, ["docker"], stderr="secret")):
            with self.assertRaises(ValueError) as exc:
                release.inspect_services("standalone")
            self.assertNotIn("secret", str(exc.exception))
