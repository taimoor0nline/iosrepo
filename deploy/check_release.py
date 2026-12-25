"""Read-only checks for a local standalone or integrated AxonForge Compose host."""
import argparse
from datetime import datetime, timezone
import http.client
import json
from pathlib import Path
import re
import subprocess
import ssl
import time
from urllib.parse import urlsplit
import sys

from recovery_manifest import required_migrations, unique_object

DEPLOY = Path(__file__).resolve().parent
SERVICES = ("db", "migrate", "engine", "api", "web")
INTEGRATIONS = "/run/axonforge/integrations"
KERBEROS = "/run/axonforge/kerberos"
NETWORKS = {"db": {"registry"}, "engine": {"engine"}, "web": {"application"},
            "api": {"registry", "engine", "application"}}
NETWORK_INSPECT = """{"internal":{{json .Internal}},
"role":{{json (index .Labels "com.docker.compose.network")}},
"project":{{json (index .Labels "com.docker.compose.project")}}}"""
# Request only these runtime fields. Never fetch container environments, command
# lines, logs, full Compose configuration, secrets or host mount source paths.
INSPECT = """{"status":{{json .State.Status}},"exitCode":{{.State.ExitCode}},
"image":{{json .Image}},"user":{{json .Config.User}},
"health":{{if .State.Health}}{{json .State.Health.Status}}{{else}}null{{end}},
"service":{{json (index .Config.Labels "com.docker.compose.service")}},
"project":{{json (index .Config.Labels "com.docker.compose.project")}},
"security":{{json .HostConfig.SecurityOpt}},"capAdd":{{json .HostConfig.CapAdd}},
"networks":{ {{range $k, $v := .NetworkSettings.Networks}}{{json $k}}:{{json $v.NetworkID}},{{end}}"_":null},
"ports":{{json .HostConfig.PortBindings}},"network":{{json .HostConfig.NetworkMode}},
"privileged":{{.HostConfig.Privileged}},"capDrop":{{json .HostConfig.CapDrop}},
"readOnly":{{.HostConfig.ReadonlyRootfs}},
"mounts":{ {{range .Mounts}}{{json .Destination}}:{{.RW}},{{end}}"_":null}}"""


def docker(*args):
    try:
        result = subprocess.run(["docker", *args], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                                stderr=subprocess.DEVNULL, check=True, timeout=15, text=True)
    except (OSError, subprocess.SubprocessError):
        raise ValueError("Local Docker command failed") from None
    return result.stdout.strip()


def identify_networks(row, cache):
    roles = {}
    for name, network_id in row["networks"].items():
        if name == "_":
            continue
        if not re.fullmatch("[0-9a-f]{64}", network_id):
            raise ValueError("Network ID unavailable")
        if network_id not in cache:
            cache[network_id] = json.loads(docker("network", "inspect", "--format", NETWORK_INSPECT, network_id))
        network = cache[network_id]
        role = network["role"]
        if (network["project"] != row["project"] or role not in NETWORKS["api"] or role in roles
                or network["internal"] is not (role in ("engine", "registry"))):
            raise ValueError("Network isolation differs from approved topology")
        roles[role] = network_id
    return roles


def compose_command(mode, kerberos=False):
    compose = ["compose", "-f", str(DEPLOY / "compose.yaml")]
    if mode == "integrated":
        compose += ["-f", str(DEPLOY / "compose.integrated.yaml")]
    if kerberos:
        compose += ["-f", str(DEPLOY / "compose.kerberos.yaml")]
    return compose


def inspect_services(mode, kerberos=False):
    compose = compose_command(mode, kerberos)
    docker(*compose, "config", "--quiet")
    rows, networks = {}, {}
    for service in SERVICES:
        container = docker(*compose, "ps", "--all", "--quiet", service)
        if not re.fullmatch(r"[0-9a-f]{12,64}", container):
            raise ValueError("Expected a single local container for " + service)
        rows[service] = json.loads(docker("inspect", "--type", "container", "--format", INSPECT, container))
        # Exited migration jobs may have no connected runtime networks.
        if service in NETWORKS:
            rows[service]["networks"] = identify_networks(rows[service], networks)
    return rows


# The Compose contract permits no unreviewed host/device mount. In particular
# a Docker socket mounted read-only still exposes privileged Docker operations.
BASE_MOUNTS = {"db": {"/run/secrets/db_password": False, "/var/lib/postgresql/data": True},
               "migrate": {"/run/secrets/registry_connection": False},
               "api": {"/run/secrets/runtime_registry_connection": False},
               "engine": {}, "web": {}}


def check_mounts(row, mode, kerberos):
    service = row["service"]
    expected = dict(BASE_MOUNTS[service])
    if mode == "integrated" and service == "api":
        expected[INTEGRATIONS] = False
    if kerberos and service in ("api", "migrate", "db"):
        expected[KERBEROS] = False
    actual = {path: value for path, value in row["mounts"].items() if path != "_"}
    if (set(actual) != set(expected)
            or any(actual[path] is not writable for path, writable in expected.items())):
        raise ValueError("Unexpected, missing or writable mount on " + service)


def check_services(rows, mode, kerberos=False):
    images = {}
    project = rows["api"]["project"]
    if not project or rows["db"]["health"] != "healthy":
        raise ValueError("Compose project or database health unavailable")
    for name in SERVICES:
        row = rows[name]
        if (row["project"] != project or row["service"] != name or row["capAdd"]
                or row["status"] != ("exited" if name == "migrate" else "running")
                or (name == "migrate" and row["exitCode"] != 0)
                or row["privileged"] is not False or row["network"] == "host"
                or not re.fullmatch("sha256:[0-9a-f]{64}", row["image"])):
            raise ValueError("Unexpected runtime or migration status for " + name)
        if name in NETWORKS and (set(row["networks"]) != NETWORKS[name] or any(
                rows["api"]["networks"].get(role) != network_id for role, network_id in row["networks"].items())):
            raise ValueError("Unexpected network membership for " + name)
        check_mounts(row, mode, kerberos)
        if name != "db":
            if not set(row["security"] or []).intersection(
                    {"no-new-privileges", "no-new-privileges:true", "no-new-privileges=true"}):
                raise ValueError("Missing privilege restriction for " + name)
            user = row["user"].split(":")[0]
            if not user or user == "root" or (user.isdigit() and int(user) == 0) or "ALL" not in (row["capDrop"] or []):
                raise ValueError("Service identity or capability mismatch for " + name)
        expected = {}
        if name in ("api", "web"):
            container_port, host_port = ("8080", "5080") if name == "api" else ("3000", "3000")
            expected = {container_port + "/tcp": [{"HostIp": "127.0.0.1", "HostPort": host_port}]}
        if (row["ports"] or {}) != expected or (name == "engine" and not row["readOnly"]):
            raise ValueError("Port or filesystem mismatch for " + name)
        images[name] = row["image"]
    if images["api"] != images["migrate"]:
        raise ValueError("API and migration images differ")
    return images


def get_local(port, path):
    # No environment proxy or automatic redirect. Only fixed loopback endpoints.
    client = http.client.HTTPConnection("127.0.0.1", port, timeout=5)
    try:
        client.request("GET", path)
        with client.getresponse() as response:
            headers = {name.lower(): value for name, value in response.getheaders()}
            return response.status, headers, response.read(1025)
    finally:
        client.close()


def check_http():
    for status in ("live", "ready"):
        code, headers, body = get_local(5080, "/health/" + status)
        if (code != 200 or len(body) > 1024 or json.loads(body).get("status") != status
                or "no-store" not in headers.get("cache-control", "")
                or headers.get("x-content-type-options") != "nosniff"
                or "frame-ancestors 'none'" not in headers.get("content-security-policy", "")):
            raise ValueError("Local API health or headers failed")
    if get_local(5080, "/api/v1/identity/me")[0] != 401:
        raise ValueError("Local identity endpoint failed anonymous denial")
    code, headers, _ = get_local(3000, "/login")
    csp = headers.get("content-security-policy", "")
    hsts = headers.get("strict-transport-security", "")
    if (code != 200 or not re.search(r"(?:^|;)\s*script-src\s+[^;]*'nonce-[a-zA-Z0-9+/=]+'", csp)
            or not re.fullmatch(r"max-age=31536000(?:;\s*includeSubDomains)?", hsts, re.IGNORECASE)):
        raise ValueError("Web login or headers failed")


def get_https(host, port, path, *, method="GET"):
    # Connect directly with normal certificate-chain and hostname verification.
    # No credentials, redirect following or trust bypass. The acknowledgement
    # probe sends an unauthenticated impossible release ID, never an actual one.
    client = http.client.HTTPSConnection(host, port, timeout=5, context=ssl.create_default_context())
    try:
        client.connect()
        cert = client.sock.getpeercert()
        days = int((ssl.cert_time_to_seconds(cert["notAfter"]) - time.time()) // 86400)
        if method == "POST":
            body = json.dumps({"releaseId": "00000000-0000-0000-0000-000000000000",
                               "releaseSequence": 0, "payloadSha256": "0" * 64})
            client.request(method, path, body, {"Content-Type": "application/json"})
        else:
            client.request(method, path)
        with client.getresponse() as response:
            headers = {name.lower(): value for name, value in response.getheaders()}
            return response.status, headers, days
    finally:
        client.close()


def check_ingress(origin, role, minimum_days):
    parsed = urlsplit(origin)
    if (not origin.isascii() or any(c.isspace() or ord(c) < 32 for c in origin)
            or any(c in origin for c in "\\%?#")
            or parsed.scheme != "https" or not parsed.hostname or parsed.username is not None
            or parsed.path not in ("", "/") or parsed.netloc.endswith(":") or parsed.port == 0
            or role not in ("web", "edge") or not 1 <= minimum_days <= 180):
        raise ValueError("Expected authorized HTTPS origin and certificate lifetime")
    host, port = parsed.hostname, parsed.port or 443
    if role == "web":
        probes = [get_https(host, port, "/login")]
        code, headers, _ = probes[0]
        if code != 200 or not re.search(r"(?:^|;)\s*script-src\s+[^;]*'nonce-[a-zA-Z0-9+/=]+'",
                                         headers.get("content-security-policy", "")):
            raise ValueError("Public login or CSP failed")
    else:
        probes = [get_https(host, port, "/api/v1/edge/configuration/acknowledgement", method="POST"),
                  get_https(host, port, "/api/v1/identity/me")]
        if probes[0][0] not in (401, 503) or probes[1][0] != 404:
            raise ValueError("Public device ingress boundary failed")
    for _, headers, days in probes:
        if days < minimum_days or not re.fullmatch(r"max-age=31536000(?:;\s*includeSubDomains)?",
                                                  headers.get("strict-transport-security", ""), re.IGNORECASE):
            raise ValueError("Public certificate lifetime or HSTS failed")
    report = {"certificateDaysRemaining": min(days for _, _, days in probes), "status": "verified"}
    if role == "edge":
        # 503 is the intentional disabled-service boundary, not evidence
        # that an enrolled gateway can exchange data.
        report["anonymousAcknowledgementStatus"] = probes[0][0]
    return report


def check_database(mode, kerberos=False):
    sql = """SELECT json_build_object('database',current_database(),'postgresMajor',
      current_setting('server_version_num')::int / 10000,'migrationIds',
      (SELECT json_agg("MigrationId" ORDER BY "MigrationId") FROM public."__EFMigrationsHistory"));"""
    row = json.loads(docker(*compose_command(mode, kerberos), "exec", "-T", "db", "psql",
                            "-X", "-qAt", "-w", "-v", "ON_ERROR_STOP=1", "-U", "axonforge", "-d", "axonforge", "-c", sql))
    if (not isinstance(row, dict) or set(row) != {"database", "postgresMajor", "migrationIds"}
            or row["database"] != "axonforge" or type(row["postgresMajor"]) is not int
            or row["postgresMajor"] < 16 or row["migrationIds"] != required_migrations()):
        raise ValueError("Registry database or release migrations differ")
    return row


def check(mode, expected, kerberos=False):
    images = check_services(inspect_services(mode, kerberos), mode, kerberos)
    if expected is not None and (type(expected.get("schemaVersion")) is not int or expected.get("schemaVersion") not in (1, 2) or expected.get("mode") != mode
                                 or expected.get("kerberos", False) is not kerberos
                                 or expected.get("state") != "checked" or expected.get("images") != images):
        raise ValueError("Expected mode or image set differs")
    database = check_database(mode, kerberos)
    if expected is not None and expected["schemaVersion"] == 2 and expected.get("database") != database:
        raise ValueError("Expected database version or migration set differs")
    check_http()
    return {"schemaVersion": 2, "mode": mode, "kerberos": kerberos, "images": images, "state": "checked",
            "generatedAt": datetime.now(timezone.utc).isoformat(),
            "comparedWithExpectedImages": expected is not None,
            "comparedWithExpectedDatabase": expected is not None and expected["schemaVersion"] == 2,
            "database": database, "databaseReadiness": "verified", "applicationReadiness": "verified",
            "productionRelease": "requires-independent-approval"}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=("standalone", "integrated"), required=True)
    parser.add_argument("--kerberos", action="store_true", help="Check the additional Kerberos overlay")
    parser.add_argument("--expect", type=Path, help="Trusted previous image report for this mode")
    parser.add_argument("--public-origin", help="Explicitly authorized public web HTTPS origin")
    parser.add_argument("--edge-origin", help="Explicitly authorized dedicated edge HTTPS origin")
    parser.add_argument("--minimum-certificate-days", type=int, choices=range(1, 181), default=30,
                        metavar="1-180")
    args = parser.parse_args()
    try:
        expected = None
        if args.expect is not None:
            with args.expect.open("rb") as stream:
                data = stream.read(65537)
            if len(data) > 65536:
                raise ValueError()
            expected = json.loads(data, object_pairs_hook=unique_object)
            if not isinstance(expected, dict):
                raise ValueError()
        report = check(args.mode, expected, args.kerberos)
        if args.public_origin or args.edge_origin:
            report["ingress"] = {role: check_ingress(origin, role, args.minimum_certificate_days)
                                 for role, origin in (("web", args.public_origin), ("edge", args.edge_origin))
                                 if origin}
        print(json.dumps(report, indent=2))
        return 0
    except (ValueError, KeyError, TypeError, AttributeError, OSError, http.client.HTTPException):
        # Error strings from subprocesses, parse failures or services may contain sensitive data.
        print("Deployment check failed. Verify local Compose state, expected images, health and headers.",
              file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
