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
# Request only these runtime fields. Never fetch container environments, command
# lines, logs, full Compose configuration, secrets or host mount source paths.
INSPECT = """{"status":{{json .State.Status}},"exitCode":{{.State.ExitCode}},
"image":{{json .Image}},"user":{{json .Config.User}},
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


def inspect_services(mode):
    compose = ["compose", "-f", str(DEPLOY / "compose.yaml")]
    if mode == "integrated":
        compose += ["-f", str(DEPLOY / "compose.integrated.yaml")]
    docker(*compose, "config", "--quiet")
    rows = {}
    for service in SERVICES:
        container = docker(*compose, "ps", "--all", "--quiet", service)
        if not re.fullmatch(r"[0-9a-f]{12,64}", container):
            raise ValueError("Expected a single local container for " + service)
        rows[service] = json.loads(docker("inspect", "--type", "container", "--format", INSPECT, container))
    return rows


def check_services(rows, mode):
    images = {}
    for name in SERVICES:
        row = rows[name]
        if (row["status"] != ("exited" if name == "migrate" else "running")
                or (name == "migrate" and row["exitCode"] != 0)
                or row["privileged"] is not False or row["network"] == "host"
                or not re.fullmatch("sha256:[0-9a-f]{64}", row["image"])):
            raise ValueError("Unexpected runtime or migration status for " + name)
        if name != "db":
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
    mounts = rows["api"]["mounts"]
    if ((mode == "integrated" and mounts.get(INTEGRATIONS) is not False)
            or (mode == "standalone" and INTEGRATIONS in mounts)):
        raise ValueError("Integration mount does not match requested mode")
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
    if (code != 200 or "'nonce-" not in headers.get("content-security-policy", "")
            or not headers.get("strict-transport-security")):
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
