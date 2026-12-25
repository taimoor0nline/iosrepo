"""Manage deployment mappings offline. No provider requests or credential reads."""
import datetime as dt
import fcntl
import ipaddress
import json
import os
from pathlib import Path
import re
import stat
import sys
import tempfile
from urllib.parse import urlsplit
import uuid

MOUNT = "/run/axonforge/integrations/"
MAX_CONFIG = 131072
PROVIDERS = {
    "Commercial": ("TenantId", {"KeyFile", "UsageReadTokenFile"}),
    "CorePlatform": ("TenantPublicId", set()),
    "Simvora": ("ProviderWorkspaceId", {"TokenFile", "ExternalOrganizationId"}),
}
FLAGS = {
    "Commercial": {"DirectoryEnabled", "UsageDeliveryEnabled", "ScheduledUsageDeliveryEnabled", "EnforceSimulationCapture"},
    "CorePlatform": set(),
    "Simvora": {"LaunchEnabled", "ResultsEnabled"},
}
USAGE = {"UsageMetricCode", "UsageStartUtc", "ScheduledUsageWorkspacesPerCycle", "ScheduledUsageParallelism"}


class SetupError(ValueError):
    pass


def require(condition, message):
    if not condition:
        raise SetupError(message)


def unique(pairs):
    keys = {name.casefold() for name, _ in pairs if name and ":" not in name}
    require(len(keys) == len(pairs), "Duplicate or ambiguous setting")
    return dict(pairs)


def check_depth(value, remaining=12):
    if isinstance(value, (list, dict)):
        require(remaining > 0, "Configuration exceeds API nesting limit")
        for item in (value.values() if isinstance(value, dict) else value):
            check_depth(item, remaining - 1)


def load(data):
    obj = json.loads(data.decode("utf-8"), object_pairs_hook=unique)
    require(isinstance(obj, dict), "Expected a JSON configuration object")
    check_depth(obj)
    return obj


def read_config(path):
    with path.open("rb") as stream:
        data = stream.read(MAX_CONFIG + 1)
    require(0 < len(data) <= MAX_CONFIG, "Invalid configuration size")
    return data


def check_id(value, canonical=False):
    require(isinstance(value, str), "Expected a non-empty UUID")
    identifier = uuid.UUID(value)
    require(identifier.int and str(identifier) == (value if canonical else value.lower()),
            "Expected a canonical non-empty UUID")
    return str(identifier)


def public_id(value):
    require(isinstance(value, str) and re.fullmatch(r"[A-Za-z0-9._-]{1,128}", value), "Invalid provider ID")


def check_origin(value):
    require(isinstance(value, str) and value.isascii() and not re.search(r"[\s\\%?#\x00-\x1f\x7f]", value),
            "Expected a trusted HTTPS origin")
    url = urlsplit(value)
    require(url.scheme == "https" and url.hostname and url.username is None and url.path in ("", "/")
            and not url.netloc.endswith(":") and url.port != 0, "Expected a trusted HTTPS origin")
    if ":" in url.hostname:
        ipaddress.IPv6Address(url.hostname)
    else:
        require(all(re.fullmatch(r"[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?", label)
                    for label in url.hostname.split(".")), "Invalid provider host")


def private_file(path):
    info = path.lstat()
    require(stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and not info.st_mode & 0o037,
            "Expected a private regular file with no additional links")
    return info


def check_secret(root, path, limit, seen):
    require(isinstance(path, str) and path.startswith(MOUNT), "Use an integration mount reference")
    name = path[len(MOUNT):]
    require(re.fullmatch(r"[A-Za-z0-9_-][A-Za-z0-9._-]{0,199}", name) and name != "config.json"
            and name not in seen, "Each credential needs a separate mounted filename")
    # Only filesystem metadata is needed. Never open or parse the credential.
    require(0 < private_file(root / name).st_size <= limit, "Credential file size outside API bounds")
    seen.add(name)


def scope(mapping):
    require(isinstance(mapping, dict), "Invalid mapping")
    return check_id(mapping.get("OrganizationId")), check_id(mapping.get("WorkspaceId"))


def check_usage_schedule(settings):
    batch = settings.get("ScheduledUsageWorkspacesPerCycle", 1)
    parallel = settings.get("ScheduledUsageParallelism", 1)
    require(type(batch) is int and 1 <= batch <= 6
            and type(parallel) is int and 1 <= parallel <= min(batch, 3),
            "Scheduled usage delivery requires bounded workspace batches and parallelism")


def check_usage(settings):
    require(not settings.get("ScheduledUsageDeliveryEnabled") or settings.get("UsageDeliveryEnabled"),
            "Scheduling requires usage delivery")
    if settings.get("UsageDeliveryEnabled"):
        metric = settings.get("UsageMetricCode")
        require(isinstance(metric, str) and re.fullmatch(r"axonforge\.[a-z0-9._-]{1,90}", metric),
                "Expected the registered lowercase AxonForge metric")
        start = settings.get("UsageStartUtc")
        require(isinstance(start, str) and re.fullmatch(
            r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|\+00:00)", start),
            "Usage delivery requires an explicit UTC cutoff")
        dt.datetime.fromisoformat(start.replace("Z", "+00:00"))


def validate(name, settings, root, seen):
    external, optional = PROVIDERS[name]
    allowed = {"BaseUrl", "Mappings", "Enabled", "AllowLoopbackFixture"} | FLAGS[name]
    if name == "Commercial":
        allowed |= {"ProductCode", "FeatureCode"} | USAGE
    require(isinstance(settings, dict) and settings.keys() <= allowed, "Unknown provider setting")
    for flag in FLAGS[name] | {"Enabled", "AllowLoopbackFixture"}:
        require(type(settings.get(flag, False)) is bool, "Use explicit boolean settings")
    require(not settings.get("AllowLoopbackFixture"), "Production setup excludes fixture mode")
    if name == "Commercial":
        check_usage_schedule(settings)
        require(settings.get("ProductCode", "AXONFORGE") in ("AXONFORGE", "axonforge"),
                "Expected the exact registered AxonForge product code")
    mappings = settings.get("Mappings", [])
    if not settings.get("Enabled"):
        require(not mappings and not any(settings.get(flag) for flag in FLAGS[name]),
                "Enable the provider before adding mappings or features")
        return
    check_origin(settings.get("BaseUrl"))
    require(isinstance(mappings, list) and mappings, "Expected scoped mappings")
    if name == "Commercial":
        feature = settings.get("FeatureCode")
        require(isinstance(feature, str) and re.fullmatch(r"axonforge\.[A-Za-z0-9._-]{1,110}", feature),
                "Expected the registered AxonForge feature")
        check_usage(settings)
    local_ids, remote_ids = set(), set()
    for mapping in mappings:
        local = scope(mapping)
        require(mapping.keys() <= {"OrganizationId", "WorkspaceId", external} | optional,
                "Unknown mapping field")
        remote = mapping.get(external)
        if name == "Commercial":
            remote = check_id(remote)
            check_secret(root, mapping.get("KeyFile"), 1024, seen)
            if "UsageReadTokenFile" in mapping:
                require(settings.get("UsageDeliveryEnabled"), "Reconciliation requires usage delivery")
                check_secret(root, mapping["UsageReadTokenFile"], 16384, seen)
        else:
            public_id(remote)
            if name == "Simvora":
                if settings.get("ResultsEnabled"):
                    check_id(remote, canonical=True)
                if settings.get("ResultsEnabled") or settings.get("LaunchEnabled") or "ExternalOrganizationId" in mapping:
                    public_id(mapping.get("ExternalOrganizationId"))
                check_secret(root, mapping.get("TokenFile"), 8192, seen)
        require(local not in local_ids and remote not in remote_ids, "Repeated workspace or provider identity")
        local_ids.add(local)
        remote_ids.add(remote)


def merge(config, additions):
    require(additions and additions.keys() <= PROVIDERS.keys(), "Only provider additions are supported")
    for name, changes in additions.items():
        require(isinstance(changes, dict) and changes, "Empty provider request")
        settings = config.setdefault(name, {})
        require(isinstance(settings, dict), "Invalid provider configuration")
        # An omitted product code already pins an active mapping to the default.
        if name == "Commercial" and settings.get("Enabled") and "ProductCode" in changes:
            require(changes["ProductCode"] == settings.get("ProductCode", "AXONFORGE"),
                    "Existing product mapping cannot be rebound")
        for key, value in changes.items():
            if key == "Mappings":
                continue
            # Scope changes and redirects have to be reviewed separately.
            require(key not in settings or settings[key] == value or
                    (key in FLAGS[name] | {"Enabled"} and value is True and settings[key] is False),
                    "Existing provider origins, usage terms and active features cannot be replaced")
            settings[key] = value
        mappings = settings.setdefault("Mappings", [])
        require(isinstance(mappings, list) and isinstance(changes.get("Mappings", []), list), "Invalid mappings")
        existing = {scope(row): row for row in mappings}
        requested = set()
        for row in changes.get("Mappings", []):
            key = scope(row)
            require(key not in requested, "Repeated workspace in request")
            requested.add(key)
            if key not in existing:
                mappings.append(row)
                continue
            current = existing[key]
            for field, value in row.items():
                require(field not in current or current[field] == value, "Existing mapping cannot be rebound")
                current[field] = value


def rotate(config, request, root):
    """Replace mounted references only; never read or copy credential contents."""
    require(set(request) == {"rotations"} and isinstance(request["rotations"], list)
            and 1 <= len(request["rotations"]) <= 100, "Expected bounded credential rotations")
    fields = {"Commercial": {"KeyFile": 1024, "UsageReadTokenFile": 16384},
              "Simvora": {"TokenFile": 8192}}
    # Reserve every currently assigned credential, including those rotated in
    # this transaction. A swap could accidentally cross two tenant identities.
    reserved = protected_references(config, root)
    for provider, allowed in fields.items():
        settings = config.get(provider, {})
        require(isinstance(settings, dict) and isinstance(settings.get("Mappings", []), list),
                "Invalid existing provider mappings")
        for row in settings.get("Mappings", []):
            require(isinstance(row, dict), "Invalid existing mapping")
            for field in allowed:
                value = row.get(field)
                if isinstance(value, str) and value.startswith(MOUNT):
                    reserved.add(value[len(MOUNT):])
    touched = set()
    for row in request["rotations"]:
        require(isinstance(row, dict) and set(row) == {"provider", "OrganizationId", "WorkspaceId",
                "field", "expected", "replacement"}, "Invalid credential rotation request")
        provider, field = row["provider"], row["field"]
        require(isinstance(provider, str) and isinstance(field, str)
                and provider in fields and field in fields[provider], "Unsupported credential field")
        local = scope(row)
        key = (provider, local, field)
        require(key not in touched, "Repeated credential rotation")
        touched.add(key)
        settings = config.get(provider, {})
        require(settings.get("Enabled") is True, "Provider must already be enabled")
        matching = [mapping for mapping in settings.get("Mappings", []) if scope(mapping) == local]
        require(len(matching) == 1 and isinstance(row["expected"], str)
                and matching[0].get(field) == row["expected"], "Current credential reference differs")
        check_secret(root, row["replacement"], fields[provider][field], reserved)
        matching[0][field] = row["replacement"]
    return len(touched)


def protected_references(config, root):
    names = set()
    for section in ("Email", "Edge", "FederatedIdentity"):
        settings = config.get(section, {})
        require(isinstance(settings, dict), "Invalid existing integration section")
        for key, value in settings.items():
            if not isinstance(value, str) or not value:
                continue
            require(key.lower() not in ("password", "encryptionkey"), "Move existing credentials to mounted files")
            if key.lower().endswith(("file", "keypath")):
                path = os.path.normpath(value)
                if path.startswith(MOUNT):
                    names.add(path[len(MOUNT):])
    # Provider updates must preserve the operator-managed alert settings and
    # cannot assign a credential already reserved for the independent audit key.
    audit = config.get("AuditExport", {})
    require(isinstance(audit, dict) and audit.keys() <= {"SigningKeyFile"},
            "Invalid audit export configuration")
    if "SigningKeyFile" in audit:
        check_secret(root, audit["SigningKeyFile"], 4096, names)
        info = private_file(root / audit["SigningKeyFile"][len(MOUNT):])
        require(stat.S_IMODE(info.st_mode) in (0o400, 0o600), "Audit signing key requires owner-only permissions")
    alerts = config.get("OperationalAlerts", {})
    require(isinstance(alerts, dict) and alerts.keys() <= {"Enabled", "IntervalMinutes", "EscalationMinutes"},
            "Invalid operational alert settings")
    interval, escalation = alerts.get("IntervalMinutes", 5), alerts.get("EscalationMinutes", 30)
    require(type(alerts.get("Enabled", False)) is bool and type(interval) is int and 1 <= interval <= 60
            and type(escalation) is int and interval <= escalation <= 1440,
            "Operational alerts require explicit boolean and bounded intervals")
    require(not alerts.get("Enabled") or config.get("Email", {}).get("Enabled") is True,
            "Operational alerts require enabled email delivery")
    return names


def file_identity(info):
    # Checking the configuration can itself update its access time.
    return (info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns)


def publish(target, data, previous, info):
    # Keep the old file visible until the complete validated replacement is durable.
    with tempfile.NamedTemporaryFile(dir=target.parent, prefix=".setup-", delete=False) as stream:
        temp = Path(stream.name)
        try:
            if info:
                os.fchown(stream.fileno(), info.st_uid, info.st_gid)
                os.fchmod(stream.fileno(), info.st_mode & 0o640)
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
            if info:
                require(file_identity(private_file(target)) == file_identity(info) and read_config(target) == previous,
                        "Configuration changed during setup")
                os.replace(temp, target)
            else:
                os.link(temp, target)
        finally:
            temp.unlink(missing_ok=True)


def run(mode, root, patch):
    require(root.is_absolute() and root.resolve() == root and root.is_dir()
            and not root.stat().st_mode & 0o027, "Choose a private absolute integration directory")
    target = root / "config.json"
    try:
        info = private_file(target)
    except FileNotFoundError:
        info = None
    previous = read_config(target) if info else None
    config = load(previous) if info else {}
    require(config.keys() <= (PROVIDERS.keys() | {"Email", "Edge", "FederatedIdentity", "AuditExport", "OperationalAlerts"}),
            "Unsupported top-level configuration section")
    before = json.dumps(config, allow_nan=False)
    rotation_count = 0
    if patch:
        require(stat.S_ISREG(patch.lstat().st_mode), "Expected a regular additions file")
        request = load(read_config(patch))
        if mode.startswith("rotate-"):
            require(info is not None, "Existing provider configuration required")
            rotation_count = rotate(config, request, root)
        else:
            merge(config, request)
    active = {name: config[name] for name in PROVIDERS if name in config}
    require(active, "No provider configuration found")
    seen = protected_references(config, root)
    for name, settings in active.items():
        validate(name, settings, root, seen)
    data = json.dumps(config, ensure_ascii=False, allow_nan=False, indent=2).encode("utf-8") + b"\n"
    require(len(data) <= MAX_CONFIG, "Configuration exceeds API size limit")
    changed = before != json.dumps(config, allow_nan=False)
    if changed and mode in ("apply", "rotate-apply"):
        publish(target, data, previous, info)
    return {"mode": mode, "changed": changed, "liveVerification": "not-performed",
            "rotationCount": rotation_count, "restartRequired": changed,
            "enabledProviders": sorted(name for name, section in active.items() if section.get("Enabled")),
            "mappingCounts": {name: len(section.get("Mappings", [])) for name, section in active.items()},
            "enabledFeatures": sorted(name + "." + key for name, section in active.items()
                                      for key in FLAGS[name] if section.get(key))}


def main(args):
    if not ((len(args) == 2 and args[0] == "check") or (len(args) == 3 and args[0] in ("preview", "apply", "rotate-preview", "rotate-apply"))):
        print("Usage: provider_setup.py check DIRECTORY | preview|apply DIRECTORY ADDITIONS.json | rotate-preview|rotate-apply DIRECTORY ROTATIONS.json", file=sys.stderr)
        return 2
    try:
        root = Path(args[1])
        fd = os.open(root, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
            report = run(args[0], root, Path(args[2]) if len(args) == 3 else None)
            if args[0] in ("apply", "rotate-apply"):
                os.fsync(fd)
        finally:
            os.close(fd)
        print(json.dumps(report))
        return 0
    except SetupError as exc:
        print(str(exc), file=sys.stderr)
    except (OSError, ValueError, TypeError, OverflowError, RecursionError):
        print("Setup blocked. Check private files, permissions, configuration and identifiers.", file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
