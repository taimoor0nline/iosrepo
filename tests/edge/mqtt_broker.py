"""Disposable TLS MQTT broker fixture for the Rust edge/API round trip."""
import datetime
import json
import os
from pathlib import Path
import secrets
import socket
import shutil
import ssl
import subprocess
import tempfile
import time
import uuid


def tls_broker_roundtrip(root, ca_cert, tls_cert, tls_key, config_path,
                         client_env, rust, run, refuse, api, api_origin,
                         session, asset, gateway):
    """Only loopback data labeled fixture is used; no equipment connection."""
    # The broker runs in a disposable container with private files separate
    # from the edge agent's API credentials and state.
    with tempfile.TemporaryDirectory(prefix="axonforge-broker-") as directory:
        _run_broker(Path(directory), root, ca_cert, tls_cert, tls_key, config_path,
                    client_env, rust, run, refuse, api, api_origin, session, asset, gateway)


def _run_broker(broker_root, root, ca_cert, tls_cert, tls_key, config_path,
                client_env, rust, run, refuse, api, api_origin, session, asset, gateway):
    folder = root / "mqtt-fixture"
    folder.mkdir(mode=0o700)
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    endpoint = f"127.0.0.1:{port}"
    topic = "fixture/site/temperature"
    reader = "fixture-reader"
    writer = "fixture-writer"
    passwords = broker_root / "passwords"
    reader_pass, writer_pass = secrets.token_hex(24), secrets.token_hex(24)
    # Disposable credentials only. Never send deployment secrets to CLI args.
    for flags, user, password in [(["-b", "-c"], reader, reader_pass),
                                  (["-b"], writer, writer_pass)]:
        result = subprocess.run(["mosquitto_passwd", "-H", "sha512-pbkdf2", *flags, str(passwords), user, password],
                                capture_output=True, timeout=5, text=True)
        assert result.returncode == 0, ("Password fixture setup failed", result.stderr)
    passwords.chmod(0o600)
    acl = broker_root / "acl"
    acl.write_text(f"user {reader}\ntopic read {topic}\n"
                   f"user {writer}\ntopic write {topic}\ntopic write fixture/other\n")
    broker_ca = broker_root / "ca.pem"
    broker_cert = broker_root / "server.pem"
    broker_key = broker_root / "server-key.pem"
    for source, destination in [(ca_cert, broker_ca), (tls_cert, broker_cert),
                                (tls_key, broker_key)]:
        shutil.copyfile(source, destination)
        destination.chmod(0o600)
    config = broker_root / "mosquitto.conf"
    config.write_text(f"listener {port} 127.0.0.1\n"
                      "cafile /mosquitto/config/ca.pem\ncertfile /mosquitto/config/server.pem\n"
                      "keyfile /mosquitto/config/server-key.pem\n"
                      "allow_anonymous false\npassword_file /mosquitto/config/passwords\n"
                      "acl_file /mosquitto/config/acl\n"
                      "persistence false\n")
    credentials = folder / "reader.json"
    credentials.write_text(json.dumps({"username": reader, "password": reader_pass}))
    credentials.chmod(0o600)
    ca_cert.chmod(0o600)
    config.chmod(0o600)
    acl.chmod(0o600)
    uid, gid = os.geteuid(), os.getegid()
    if uid == 0:
        uid = gid = 1883
        for entry in [broker_root, *broker_root.iterdir()]:
            os.chown(entry, uid, gid)
    image = "eclipse-mosquitto:2.0.22"
    pulled = subprocess.run(["docker", "pull", image], capture_output=True, text=True, timeout=120)
    assert pulled.returncode == 0, ("Disposable broker image unavailable", pulled.stderr)
    name = "axonforge-mqtt-fixture-" + uuid.uuid4().hex
    log = folder / "broker.log"
    with log.open("wb") as output:
        broker = subprocess.Popen(["docker", "run", "--rm", "--network", "host",
                                  "--name", name, "--user", f"{uid}:{gid}",
                                  "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
                                  "--read-only", "-v", f"{broker_root}:/mosquitto/config:ro",
                                  "--entrypoint", "/usr/sbin/mosquitto", image,
                                  "-c", "/mosquitto/config/mosquitto.conf"],
                                  stdout=output, stderr=subprocess.STDOUT)
        try:
            context = ssl.create_default_context(cafile=str(ca_cert))
            deadline = time.monotonic() + 20
            while True:
                assert broker.poll() is None, ("TLS fixture broker failed to start", log.read_text(errors="replace"))
                try:
                    with socket.create_connection(("127.0.0.1", port), timeout=.5) as conn:
                        with context.wrap_socket(conn, server_hostname="127.0.0.1"):
                            break
                except (OSError, ssl.SSLError):
                    assert time.monotonic() < deadline, ("TLS fixture broker not ready", log.read_text(errors="replace"))
                    time.sleep(.1)

            mapping = api(api_origin, "channels", "POST", {
                "assetId": asset, "gatewayId": gateway, "code": "MQTT-TLS",
                "name": "TLS broker fixture", "protocol": "mqtt",
                "sourceRef": "fixture.mqtt.tls", "unit": "Cel",
                "sourceKind": "fixture", "minIntervalSeconds": 5,
            }, "Bearer", session, 201)
            api(api_origin, "channels/" + mapping["id"] + "/approve", "POST",
                {"version": mapping["version"], "approvalReference": "MQTT-TLS-FIXTURE"},
                "Bearer", session)
            assert run("once") == "online"
            local = {
                "sourceRef": "fixture.mqtt.tls", "protocol": "mqtt",
                "sourceKind": "fixture", "endpoint": endpoint, "unit": "Cel",
                "broker": {"topic": topic, "clientId": "fixture-tls-edge",
                           "caFile": str(ca_cert), "credentialsFile": str(credentials)}
            }
            def configure(value):
                config_path.write_text(json.dumps([value]))
                config_path.chmod(0o600)
                client_env["AXONFORGE_EDGE_CONNECTORS"] = str(config_path)
            def pending():
                return json.loads(run("queue-status"))["pending"]
            def sample(value, unit="Cel"):
                return {"observedAt": datetime.datetime.now(datetime.timezone.utc).isoformat(),
                        "value": value, "quality": "uncertain", "unit": unit}
            def publish(name, payload, retained=False):
                args = ["mosquitto_pub", "-h", "127.0.0.1", "-p", str(port),
                        "--cafile", str(ca_cert), "-u", writer, "-P", writer_pass,
                        "-t", name, "-q", "1", "-m", json.dumps(payload)]
                if retained:
                    args.append("-r")
                result = subprocess.run(args, capture_output=True, timeout=4, text=True)
                assert result.returncode == 0, ("Disposable MQTT publish failed", result.stderr)
            def exchange(name, payload, accepted):
                child = subprocess.Popen([rust, "collect"], env=client_env,
                                         stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                         text=True)
                try:
                    deadline = time.monotonic() + 9
                    while child.poll() is None and time.monotonic() < deadline:
                        publish(name, payload)
                        time.sleep(.15)
                    out, err = child.communicate(timeout=2)
                    assert (child.returncode == 0) == accepted, (out, err)
                    if accepted:
                        assert out.strip() == "collected 1", out
                finally:
                    if child.poll() is None:
                        child.kill()
                        child.wait()
            configure({**local, "unit": "wrong-unit"})
            refuse("collect", {})
            configure({**local, "broker": {**local["broker"], "topic": "fixture/#"}})
            refuse("collect", {})
            configure(local)
            credentials.chmod(0o644)
            refuse("collect", {})
            credentials.chmod(0o600)
            symlink = folder / "linked-reader.json"
            symlink.symlink_to(credentials)
            configure({**local, "broker": {**local["broker"], "credentialsFile": str(symlink)}})
            refuse("collect", {})
            configure(local)
            credentials.write_text(json.dumps({"username": reader, "password": "invalid"}))
            refuse("collect", {})
            credentials.write_text(json.dumps({"username": reader, "password": reader_pass}))
            assert pending() == 0

            # An unrelated CA must not authenticate this broker.
            wrong = folder / "wrong-ca.pem"
            subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes",
                            "-days", "1", "-subj", "/CN=Unrelated fixture CA",
                            "-keyout", str(folder / "wrong-key.pem"), "-out", str(wrong)],
                           check=True, capture_output=True, timeout=10)
            wrong.chmod(0o600)
            configure({**local, "broker": {**local["broker"], "caFile": str(wrong)}})
            refuse("collect", {})
            configure(local)

            # The retained replay must never count as a live observation.
            publish(topic, sample(999.0), retained=True)
            refuse("collect", {})
            assert pending() == 0
            exchange("fixture/other", sample(999.0), False)
            exchange(topic, sample(999.0, "wrong-unit"), False)
            assert pending() == 0
            exchange(topic, sample(42.25), True)
            assert pending() == 1
            assert run("collect") == "collected 0"  # minimum interval
            assert run("once") == "online"
            result = api(api_origin, "observations?channelId=" + mapping["id"],
                         scheme="Bearer", token=session)
            assert result["totalCount"] == 1
            assert result["items"][0]["value"] == 42.25
            assert result["items"][0]["sourceKind"] == "fixture"
            assert result["items"][0]["quality"] == "uncertain"
            assert pending() == 0
            print("Rust MQTT broker: TLS CA and credential rejection, exact topic, "
                  "retained replay rejection, approved unit, interval and upload passed")
        finally:
            client_env.pop("AXONFORGE_EDGE_CONNECTORS", None)
            subprocess.run(["docker", "rm", "-f", name], capture_output=True, timeout=15)
            if broker.poll() is None:
                broker.terminate()
            try:
                broker.wait(5)
            except subprocess.TimeoutExpired:
                broker.kill()
                broker.wait()
