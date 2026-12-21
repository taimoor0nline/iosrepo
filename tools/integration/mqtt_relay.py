"""Forward authorized scalar observations to the existing read-only MQTT ingest topic.

Operator-owned local pipeline only; no subscriptions, commands, retained messages,
or automatic retry. The broker ACL and approved edge mapping remain authoritative.
"""
import argparse
import datetime as dt
import ipaddress
import json
import os
from pathlib import Path
import re
import ssl
import stat
import sys
import time

from observation import envelope


def unique_object(pairs):
    out = {}
    for key, value in pairs:
        if key in out:
            raise ValueError("Duplicate field")
        out[key] = value
    return out


def strict_json(value):
    return json.loads(value, object_pairs_hook=unique_object,
                      parse_constant=lambda _: (_ for _ in ()).throw(ValueError("Non-finite JSON")))


def private_bytes(path, maximum):
    if not isinstance(path, str) or not os.path.isabs(path):
        raise ValueError("Use an absolute private regular file")
    # O_NOFOLLOW and fstat avoid trusting a link or a pre-open permission check.
    fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    with os.fdopen(fd, "rb") as file:
        info = os.fstat(file.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_mode & 0o077 or info.st_uid != os.getuid():
            raise ValueError("File must be owned and private to the relay service account")
        data = file.read(maximum + 1)
    if not data or len(data) > maximum:
        raise ValueError("Invalid file size")
    return data


def validate_config(config):
    required = {"sourceKind", "host", "port", "topic", "clientId", "unit", "minIntervalSeconds"}
    optional = {"caFile", "credentialsFile"}
    if not isinstance(config, dict) or not required <= config.keys() or config.keys() - (required | optional):
        raise ValueError("Invalid local relay configuration")
    host = ipaddress.ip_address(config["host"])
    if (host.is_unspecified or host.is_multicast or not isinstance(config["host"], str)
            or "%" in config["host"] or getattr(host, "ipv4_mapped", None) is not None
            or host == ipaddress.ip_address("255.255.255.255")):
        raise ValueError("Use an approved broker IP")
    if type(config["port"]) is not int or not 1 <= config["port"] <= 65535:
        raise ValueError("Invalid broker port")
    topic = config["topic"]
    if not isinstance(topic, str) or not topic or len(topic.encode("utf-8")) > 256 or topic.startswith("$") or any(c in topic for c in "#+") or not all(c.isprintable() for c in topic):
        raise ValueError("Use one exact approved observation topic")
    if not isinstance(config["clientId"], str) or not re.fullmatch(r"[A-Za-z0-9_-]{1,64}", config["clientId"]):
        raise ValueError("Invalid relay client ID")
    interval = config["minIntervalSeconds"]
    if type(interval) is not int or not 1 <= interval <= 3600:
        raise ValueError("Invalid sampling interval")
    envelope(0, config["unit"], "uncertain", dt.datetime.now(dt.timezone.utc))
    if config["sourceKind"] == "fixture":
        if not host.is_loopback or config.keys() & optional:
            raise ValueError("Fixture relay must use a disposable loopback broker")
    elif config["sourceKind"] == "measured":
        if not optional <= config.keys() or not all(isinstance(config[key], str) and os.path.isabs(config[key]) for key in optional):
            raise ValueError("Measured relay requires private TLS CA and credential files")
    else:
        raise ValueError("Explicit source provenance required")
    return config


def _prepare(line, unit, now, source_kind):
    if len(line) > 1024:
        raise ValueError("Observation exceeds broker limit")
    value = strict_json(line)
    if not isinstance(value, dict):
        raise ValueError("Unexpected observation shape")
    # Untagged legacy producers may only feed a disposable fixture. Remove the
    # local pipe tag after validation to preserve the Rust broker wire format.
    if source_kind not in ("fixture", "measured") or value.pop("sourceKind", "fixture") != source_kind:
        raise ValueError("Local source provenance does not match the relay")
    if set(value) != {"observedAt", "value", "quality", "unit"}:
        raise ValueError("Unexpected observation shape")
    if value["unit"] != unit or value["quality"] != "uncertain":
        raise ValueError("Scalar unit/quality mismatch")
    stamp = value["observedAt"]
    if not isinstance(stamp, str) or not re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,6})?Z", stamp):
        raise ValueError("Expected explicit UTC receipt time")
    received = dt.datetime.fromisoformat(stamp[:-1] + "+00:00")
    if received > now + dt.timedelta(seconds=1) or received < now - dt.timedelta(seconds=5):
        raise ValueError("Stale or future observation")
    return envelope(value["value"], unit, "uncertain", received), received


def normalize(line, unit, now, source_kind="fixture"):
    return _prepare(line, unit, now, source_kind)[0]


def relay(stream, config, publish, clock=time.monotonic, utc=lambda: dt.datetime.now(dt.timezone.utc)):
    last = None
    last_received = None
    interval = dt.timedelta(seconds=config["minIntervalSeconds"])
    while line := stream.readline(1026):
        if not line.endswith(b"\n") or len(line) > 1025:
            raise ValueError("Expected a bounded newline-delimited observation")
        payload, received = _prepare(line[:-1], config["unit"], utc(), config["sourceKind"])
        current = clock()
        if last is not None and (current - last < config["minIntervalSeconds"] or received - last_received < interval):
            continue
        publish(payload)
        last, last_received = clock(), received


def run(config, stream):
    import paho.mqtt.client as mqtt
    # Distribution packages still ship Paho 1.x without callback versioning.
    options = {"callback_api_version": mqtt.CallbackAPIVersion.VERSION2} if hasattr(mqtt, "CallbackAPIVersion") else {}
    client = mqtt.Client(client_id=config["clientId"], protocol=mqtt.MQTTv311,
                         clean_session=True, reconnect_on_failure=False, **options)
    client.max_queued_messages_set(1)
    client.max_inflight_messages_set(1)
    if config["sourceKind"] == "measured":
        ca = private_bytes(config["caFile"], 65536).decode("ascii")
        creds = strict_json(private_bytes(config["credentialsFile"], 4096))
        if (not isinstance(creds, dict) or set(creds) != {"username", "password"}
                or not isinstance(creds["username"], str) or not 1 <= len(creds["username"].encode()) <= 256
                or not isinstance(creds["password"], str) or not 1 <= len(creds["password"].encode()) <= 1024):
            raise ValueError("Invalid credential configuration")
        context = ssl.create_default_context(ssl.Purpose.SERVER_AUTH, cadata=ca)
        client.tls_set_context(context)
        client.username_pw_set(creds["username"], creds["password"])
    client.connect(config["host"], config["port"], keepalive=10)
    client.loop_start()
    try:
        deadline = time.monotonic() + 3
        while not client.is_connected():
            if time.monotonic() >= deadline:
                raise RuntimeError("MQTT connection unavailable")
            time.sleep(0.05)
        def publish(payload):
            if not client.is_connected():
                raise RuntimeError("MQTT connection lost")
            receipt = client.publish(config["topic"], payload, qos=1, retain=False)
            receipt.wait_for_publish(timeout=3)
            if not receipt.is_published():
                raise RuntimeError("MQTT receipt unavailable")
        relay(stream, config, publish)
    finally:
        client.disconnect()
        client.loop_stop()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", required=True, help="Private operator-owned relay configuration JSON")
    args = parser.parse_args()
    try:
        config = validate_config(strict_json(private_bytes(args.config, 8192)))
        run(config, sys.stdin.buffer)
    except (ValueError, TypeError, OverflowError, RuntimeError, OSError, ImportError):
        print("Relay stopped: invalid local configuration/sample or broker unavailable", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
