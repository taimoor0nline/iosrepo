"""Compare one approved OEM signal with a trusted site policy and native mapping offline."""
import argparse
from decimal import Decimal, InvalidOperation
import hashlib
import ipaddress
import json
import re
import sys
from uuid import UUID

from mqtt_relay import private_bytes, unique_object

FORMATS = ("u16", "i16", "u32-be", "i32-be", "f32-be", "u32-word-swap", "i32-word-swap", "f32-word-swap")
SETTINGS = {"unitId", "register", "registerTable", "registerFormat", "scale"}
IDENTITY = {"vendor", "productCode", "firmwareRevision", "manualReference"}
PROFILE = {"profileId", "profileRevision", "manufacturer", "model", "revision", "approvalReference"}
SOURCE = {"sourceRef", "protocol", "unit"}


class Mismatch(ValueError):
    """Only fixed messages may reach the operator."""


def require(condition, message):
    if not condition:
        raise Mismatch(message)


def parse(value):
    def reject_constant(_):
        raise ValueError("Non-finite number")

    return json.loads(value, object_pairs_hook=unique_object, parse_float=Decimal, parse_constant=reject_constant)


def valid_id(value):
    if not isinstance(value, str):
        return False
    parsed = UUID(value)
    return str(parsed) == value.lower() and parsed.int != 0


def integer(value, lo, hi):
    return type(value) is int and lo <= value <= hi


def check_registers(settings):
    require(isinstance(settings, dict) and settings.keys() == SETTINGS, "Expected five Modbus settings")
    fmt, scale = settings["registerFormat"], settings["scale"]
    require(fmt in FORMATS and settings["registerTable"] in ("input", "holding"),
            "Unsupported register format or table")
    require(integer(settings["unitId"], 1, 247)
            and integer(settings["register"], 0, 65535 if fmt in ("u16", "i16") else 65534),
            "Invalid unit ID or register span")
    # Compare decimal values exactly, while checking the native f64 conversion does not underflow.
    require(type(scale) in (int, Decimal) and -10**9 <= scale <= 10**9 and float(scale) != 0,
            "Invalid register scale")


def check_endpoint(endpoint, kind):
    address, _, port = endpoint.rpartition(":")
    if address.startswith("[") and address.endswith("]") and "%" not in address:
        ip = ipaddress.IPv6Address(address[1:-1])
    else:
        ip = ipaddress.IPv4Address(address)
    require(re.fullmatch("[0-9]{1,5}", port) and 1 <= int(port) <= 65535
            and not ip.is_unspecified and not ip.is_multicast and (kind != "fixture" or ip.is_loopback),
            "Invalid numeric endpoint for source kind")


def check(export, policy_bytes, map_bytes, key):
    policy = parse(policy_bytes.decode())
    require(policy.keys() == PROFILE | {"exportSha256", "assetId", "signalKey", "channel", "identity", "endpoint"}
            and hashlib.sha256(export).hexdigest() == policy["exportSha256"], "Policy or document digest mismatch")
    doc = parse(export.decode())
    require(doc.keys() == PROFILE | {"kind", "schemaVersion", "readOnly", "parameters", "signals", "reference"}
            and doc["kind"] == "oem-documentation" and integer(doc["schemaVersion"], 1, 1)
            and doc["readOnly"] is True and integer(doc["revision"], 1, 2**31-1)
            and integer(policy["revision"], 1, 2**31-1)
            and valid_id(doc["profileId"]) and valid_id(doc["profileRevision"])
            and all(isinstance(doc[k], str) and doc[k].strip()
                    for k in ("manufacturer", "model", "reference", "approvalReference"))
            and all(doc[k] == policy[k] for k in PROFILE), "OEM profile or approval mismatch")

    signals, channel = doc["signals"], policy["channel"]
    require(re.fullmatch(r"[A-Za-z][A-Za-z0-9._-]{0,63}", key) and key == policy["signalKey"]
            and isinstance(signals, list) and 1 <= len(signals) <= 128
            and sum(s["key"].lower() == key.lower() for s in signals) == 1, "Missing or ambiguous signal")
    signal = next(s for s in signals if s["key"].lower() == key.lower())
    source = signal["sourceRef"]
    require(signal["protocol"] == channel["protocol"] == "modbus-tcp", "Unsupported protocol")
    require(signal.keys() == SOURCE | {"key", "label", "settings"} and signal["label"].strip()
            and signal["key"] == key and re.fullmatch(r"[a-zA-Z0-9_.-]{1,120}", source)
            and sum(s["protocol"].lower() == "modbus-tcp" and s["sourceRef"] == source for s in signals) == 1,
            "Invalid or ambiguous signal source")
    require(channel.keys() == SOURCE | {"id", "assetId", "code", "sourceKind", "minIntervalSeconds", "approvedRevision"}
            and all(valid_id(channel[k]) for k in ("id", "assetId", "approvedRevision"))
            and channel["assetId"] == policy["assetId"] and channel["code"].strip()
            and channel["sourceKind"] in ("fixture", "measured")
            and integer(channel["minIntervalSeconds"], 1, 3600), "Invalid channel approval or asset")

    mappings = parse(map_bytes.decode())
    require(isinstance(mappings, list) and 1 <= len(mappings) <= 16
            and len({m["sourceRef"] for m in mappings}) == len(mappings), "Invalid or duplicate local mappings")
    mapping = next((m for m in mappings if m["sourceRef"] == source), None)
    require(mapping is not None, "Local connection missing")
    require(mapping["protocol"] == "modbus-tcp", "Unsupported protocol")
    require(mapping.keys() <= SOURCE | SETTINGS | {"sourceKind", "endpoint", "oem", "broker"}
            and mapping.get("broker") is None and mapping["endpoint"] == policy["endpoint"]
            and mapping["sourceKind"] == channel["sourceKind"] and channel["unit"].strip()
            and len(channel["unit"].encode()) <= 128
            and all(mapping[k] == channel[k] == signal[k] for k in SOURCE), "Local source or endpoint mismatch")
    check_endpoint(mapping["endpoint"], channel["sourceKind"])

    identity = policy["identity"]
    require(identity.keys() == IDENTITY and all(re.fullmatch(r"[ -~]{1,64}", v) and v.strip() == v
                                                for v in identity.values())
            and mapping.get("oem") == dict(identity, channelId=channel["id"], approvedRevision=channel["approvedRevision"]),
            "OEM identity or channel approval mismatch")
    local = {k: mapping.get(k) for k in SETTINGS}
    for name, default in (("registerTable", "input"), ("registerFormat", "u16")):
        if local[name] is None:
            local[name] = default
    expected = parse(signal["settings"])
    check_registers(local)
    check_registers(expected)
    require(local == expected, "Register settings mismatch")


class PrivateParser(argparse.ArgumentParser):
    def error(self, message):
        self.exit(2, "Invalid arguments. Use --help for usage.\n")


def main():
    parser = PrivateParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--export", required=True)
    parser.add_argument("--policy", required=True)
    parser.add_argument("--connections", required=True)
    parser.add_argument("--signal", required=True)
    args = parser.parse_args()
    try:
        check(private_bytes(args.export, 262144), private_bytes(args.policy, 16384),
              private_bytes(args.connections, 65536), args.signal)
    except Mismatch as error:
        print(error, file=sys.stderr)
        return 1
    except (ValueError, OSError, TypeError, AttributeError, KeyError, RecursionError, OverflowError, InvalidOperation):
        print("Invalid input or unreadable private file", file=sys.stderr)
        return 1
    print("Selected Modbus TCP mapping matches the local policy and OEM document. Offline comparison only.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
