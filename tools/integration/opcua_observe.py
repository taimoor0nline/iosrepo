"""Site-local read-only OPC UA scalar observer for the existing MQTT relay."""
import argparse
import asyncio
import datetime as dt
import hmac
import ipaddress
import logging
import math
import os
import re
import sys
from urllib.parse import urlsplit

from mqtt_relay import private_bytes, strict_json
from observation import envelope

BASE = {"sourceKind", "endpoint", "namespaceUri", "identifier", "unit",
        "minIntervalSeconds", "maxSourceAgeSeconds"}
SECURITY_FILES = {"serverCertificateFile", "clientCertificateFile", "clientKeyFile", "credentialsFile"}
SECURITY_URIS = {"serverApplicationUri", "clientApplicationUri"}
NUMBER_TYPES = {"SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Float", "Double"}


def bounded(text, maximum):
    return isinstance(text, str) and 0 < len(text.encode("utf-8")) <= maximum and all(c.isprintable() for c in text)


def uri(value):
    return bounded(value, 256) and bool(re.fullmatch(r"(?:urn:|https?://)[^\s]+", value))


def validate_config(config):
    if not isinstance(config, dict) or not BASE <= config.keys() or config.keys() - (BASE | {"security"}):
        raise ValueError("Invalid OPC UA configuration")
    endpoint = config["endpoint"]
    if not bounded(endpoint, 256) or not endpoint.startswith("opc.tcp://") or any(c.isspace() for c in endpoint):
        raise ValueError("Invalid endpoint")
    parsed = urlsplit(endpoint)
    if (parsed.scheme != "opc.tcp" or not parsed.hostname or parsed.username is not None
            or parsed.password is not None or "?" in endpoint or "#" in endpoint or "%" in parsed.hostname
            or parsed.port is None or parsed.port < 1):
        raise ValueError("Use an explicit OPC UA IP and port without credentials")
    ip = ipaddress.ip_address(parsed.hostname)
    if (ip.is_unspecified or ip.is_multicast or getattr(ip, "ipv4_mapped", None) is not None
            or ip == ipaddress.ip_address("255.255.255.255")):
        raise ValueError("Invalid equipment address")
    if config["sourceKind"] == "fixture":
        if not ip.is_loopback:
            raise ValueError("Fixtures may only use loopback")
    elif config["sourceKind"] == "measured":
        if "security" not in config:
            raise ValueError("Measured sources require pinned signed/encrypted sessions")
    else:
        raise ValueError("Explicit source provenance is required")
    if "security" in config:
        security = config["security"]
        if (not isinstance(security, dict) or security.keys() != SECURITY_FILES | SECURITY_URIS
                or not all(bounded(security[k], 1024) and os.path.isabs(security[k]) for k in SECURITY_FILES)
                or not all(uri(security[k]) for k in SECURITY_URIS)
                or security["clientApplicationUri"] == security["serverApplicationUri"]):
            raise ValueError("Invalid pinned certificate/credential configuration")
    if not uri(config["namespaceUri"]) or config["namespaceUri"] == "http://opcfoundation.org/UA/":
        raise ValueError("Explicit custom namespace URI required")
    identifier = config["identifier"]
    if not ((type(identifier) is int and 0 <= identifier <= 4294967295)
            or (isinstance(identifier, str) and bounded(identifier, 256))):
        raise ValueError("Use one exact numeric or string node identifier")
    for key in ("minIntervalSeconds", "maxSourceAgeSeconds"):
        if type(config[key]) is not int or not 1 <= config[key] <= 3600:
            raise ValueError("Invalid sampling/freshness interval")
    envelope(0, config["unit"], "uncertain", dt.datetime.now(dt.timezone.utc))
    return config


def namespace_index(namespaces, expected):
    if not isinstance(namespaces, list) or not 1 <= len(namespaces) <= 256:
        raise ValueError("Invalid namespace array")
    matches = [i for i, value in enumerate(namespaces) if value == expected]
    if len(matches) != 1 or matches[0] == 0:
        raise ValueError("Approved namespace missing or ambiguous")
    return matches[0]


def normalize_value(data, config, received, previous_source=None):
    # Only explicit scalar numerical variants with a good OPC UA status are
    # usable. Do not relabel good status as verified measurement quality.
    if (data is None or data.StatusCode is None or not data.StatusCode.is_good()
            or data.Value is None or data.Value.is_array
            or data.Value.VariantType.name not in NUMBER_TYPES):
        raise ValueError("OPC UA status or variant is not an approved scalar")
    raw = data.Value.Value
    if (type(raw) not in (int, float) or (type(raw) is int and abs(raw) > 2**53) or not math.isfinite(raw)):
        raise ValueError("Non-finite or lossy numerical value")
    source = data.SourceTimestamp
    if source is None and config["sourceKind"] == "measured":
        raise ValueError("A measured node requires a source timestamp")
    if source is not None:
        if (not isinstance(source, dt.datetime) or source.utcoffset() != dt.timedelta(0)
                or source > received + dt.timedelta(seconds=1)
                or source < received - dt.timedelta(seconds=config["maxSourceAgeSeconds"])):
            raise ValueError("Stale or invalid source timestamp")
        if previous_source is not None:
            if source < previous_source:
                raise ValueError("Source timestamp moved backwards")
            if source == previous_source:
                return None
    return envelope(raw, config["unit"], "uncertain", received, config["sourceKind"])


def check_certificate(certificate, application_uri, ip=None):
    from cryptography import x509
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.x509.oid import ExtendedKeyUsageOID
    now = dt.datetime.now(dt.timezone.utc)
    if not certificate.not_valid_before_utc <= now <= certificate.not_valid_after_utc:
        raise ValueError("Application certificate expired or not yet valid")
    key = certificate.public_key()
    if not isinstance(key, rsa.RSAPublicKey) or not 2048 <= key.key_size <= 4096:
        raise ValueError("Expected a supported RSA application certificate")
    usage = certificate.extensions.get_extension_for_class(x509.ExtendedKeyUsage).value
    purpose = ExtendedKeyUsageOID.SERVER_AUTH if ip is not None else ExtendedKeyUsageOID.CLIENT_AUTH
    if purpose not in usage:
        raise ValueError("Application certificate purpose mismatch")
    san = certificate.extensions.get_extension_for_class(x509.SubjectAlternativeName).value
    if application_uri not in san.get_values_for_type(x509.UniformResourceIdentifier):
        raise ValueError("Application URI missing from pinned certificate")
    if ip is not None and ip not in san.get_values_for_type(x509.IPAddress):
        raise ValueError("Server IP missing from pinned certificate")


async def configure_security(client, config):
    from asyncua import ua
    from asyncua.crypto.security_policies import SecurityPolicyBasic256Sha256
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes

    settings = config["security"]
    server = private_bytes(settings["serverCertificateFile"], 65536)
    certificate = private_bytes(settings["clientCertificateFile"], 65536)
    key = private_bytes(settings["clientKeyFile"], 65536)
    credentials = strict_json(private_bytes(settings["credentialsFile"], 4096))
    if (not isinstance(credentials, dict) or set(credentials) != {"username", "password"}
            or not bounded(credentials["username"], 256) or not bounded(credentials["password"], 1024)):
        raise ValueError("Invalid OPC UA credentials")
    server_cert = x509.load_der_x509_certificate(server)
    client_cert = x509.load_der_x509_certificate(certificate)
    ip = ipaddress.ip_address(urlsplit(config["endpoint"]).hostname)
    check_certificate(server_cert, settings["serverApplicationUri"], ip)
    check_certificate(client_cert, settings["clientApplicationUri"])
    fingerprint = server_cert.fingerprint(hashes.SHA256())
    verified = False

    async def validate_peer(peer, description):
        nonlocal verified
        if (description.ApplicationUri != settings["serverApplicationUri"]
                or not hmac.compare_digest(peer.fingerprint(hashes.SHA256()), fingerprint)):
            raise ValueError("Unexpected OPC UA peer certificate")
        check_certificate(peer, settings["serverApplicationUri"], ip)
        verified = True

    client.application_uri = settings["clientApplicationUri"]
    client.certificate_validator = validate_peer
    await client.set_security(SecurityPolicyBasic256Sha256, certificate, key,
                              server_certificate=server, mode=ua.MessageSecurityMode.SignAndEncrypt)
    client.set_user(credentials["username"])
    client.set_password(credentials["password"])
    return lambda: verified


async def observe(config, emit, continuous=False):
    from asyncua import Client, ua
    config = validate_config(config)
    client = Client(config["endpoint"], timeout=4)
    client.max_messagesize = 1024 * 1024
    client.max_chunkcount = 16
    client.secure_channel_timeout = 60000
    client.session_timeout = 60000
    verified = None
    connected = False
    try:
        if "security" in config:
            verified = await asyncio.wait_for(configure_security(client, config), 5)
        await asyncio.wait_for(client.connect(auto_reconnect=False), 12)
        connected = True
        if verified is not None and not verified():
            raise ValueError("Secure peer validation did not run")
        namespaces = await asyncio.wait_for(client.get_namespace_array(), 5)
        index = namespace_index(namespaces, config["namespaceUri"])
        node = client.get_node(ua.NodeId(config["identifier"], index))
        previous_source = None
        while True:
            # The documented node's Value attribute is the only equipment read.
            # No browse/scan, writes, method calls, or subscriptions are exposed.
            data = await asyncio.wait_for(node.read_data_value(raise_on_bad_status=False), 5)
            payload = normalize_value(data, config, dt.datetime.now(dt.timezone.utc), previous_source)
            if payload is not None:
                emit(payload)
                previous_source = data.SourceTimestamp
            if not continuous:
                break
            await asyncio.sleep(config["minIntervalSeconds"])
    finally:
        try:
            if connected:
                await asyncio.wait_for(client.disconnect(), 5)
            else:
                client.disconnect_socket()
        except Exception:
            # Closing the transport is best-effort after a failed handshake.
            try:
                client.disconnect_socket()
            except Exception:
                pass


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", required=True, help="Private operator-owned OPC UA mapping JSON")
    parser.add_argument("--continuous", action="store_true", help="Read at the approved interval until stopped")
    args = parser.parse_args()
    # Do not log library internals, device identifiers or credential material.
    logging.disable(logging.CRITICAL)
    try:
        config = validate_config(strict_json(private_bytes(args.config, 8192)))
        asyncio.run(observe(config, lambda payload: print(payload, flush=True), args.continuous))
    except KeyboardInterrupt:
        return 130
    except Exception:
        print("OPC UA observer stopped: configuration, trust, source data or connection unavailable", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
