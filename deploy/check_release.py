"""Read-only checks for a local standalone or integrated AxonForge Compose host."""
import argparse
from datetime import datetime, timezone
import http.client
import json
from pathlib import Path
import re
import subprocess
import sys

DEPLOY = Path(__file__).resolve().parent
SERVICES = ("db", "migrate", "engine", "api", "web")
INTEGRATIONS = "/run/axonforge/integrations"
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


def inspect_services(mode):
    compose = ["compose", "-f", str(DEPLOY / "compose.yaml")]
    if mode == "integrated":
        compose += ["-f", str(DEPLOY / "compose.integrated.yaml")]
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


def check_services(rows, mode):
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
        integration_paths = {key: rw for key, rw in row["mounts"].items()
                             if key == INTEGRATIONS or key.startswith(INTEGRATIONS + "/")}
        if mode == "integrated" and name == "api":
            if set(integration_paths) != {INTEGRATIONS} or integration_paths[INTEGRATIONS] is not False:
                raise ValueError("Expected read-only API integration mount")
        elif integration_paths:
            raise ValueError("Unexpected integration mount on " + name)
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


def check(mode, expected):
    images = check_services(inspect_services(mode), mode)
    if expected is not None and (expected.get("schemaVersion") != 1 or expected.get("mode") != mode
                                 or expected.get("state") != "checked" or expected.get("images") != images):
        raise ValueError("Expected mode or image set differs")
    check_http()
    return {"schemaVersion": 1, "mode": mode, "images": images, "state": "checked",
            "generatedAt": datetime.now(timezone.utc).isoformat(),
            "comparedWithExpectedImages": expected is not None,
            "productionRelease": "requires-independent-approval"}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=("standalone", "integrated"), required=True)
    parser.add_argument("--expect", type=Path, help="Trusted previous image report for this mode")
    args = parser.parse_args()
    try:
        expected = None
        if args.expect is not None:
            with args.expect.open("rb") as stream:
                data = stream.read(8193)
            if len(data) > 8192:
                raise ValueError()
            expected = json.loads(data)
            if not isinstance(expected, dict):
                raise ValueError()
        print(json.dumps(check(args.mode, expected), indent=2))
        return 0
    except (ValueError, KeyError, TypeError, AttributeError, OSError, http.client.HTTPException):
        # Error strings from subprocesses, parse failures or services may contain sensitive data.
        print("Deployment check failed. Verify local Compose state, expected images, health and headers.",
              file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
