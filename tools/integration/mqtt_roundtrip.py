"""Disposable loopback broker test for the local scalar relay; no hardware."""
import datetime as dt
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading
import time

import paho.mqtt.client as mqtt
from observation import envelope


def main():
    with socket.socket() as reserve:
        reserve.bind(("127.0.0.1", 0))
        port = reserve.getsockname()[1]
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        # Broker reads its configuration as its unprivileged service account.
        root.chmod(0o755)
        broker_conf = root / "broker.conf"
        broker_conf.write_text(f"listener {port} 127.0.0.1\nallow_anonymous true\npersistence false\n")
        broker = subprocess.Popen(["mosquitto", "-c", str(broker_conf)],
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        options = {"callback_api_version": mqtt.CallbackAPIVersion.VERSION2} if hasattr(mqtt, "CallbackAPIVersion") else {}
        subscriber = mqtt.Client(client_id="axonforge-fixture-reader", protocol=mqtt.MQTTv311, **options)
        topic = "axonforge/fixture/scalar"
        subscribed = threading.Event()
        received = threading.Event()
        messages = []
        subscriber.on_subscribe = lambda *args: subscribed.set()
        def message(client, userdata, packet):
            messages.append((packet.topic, packet.payload, packet.qos, packet.retain))
            received.set()
        subscriber.on_message = message
        try:
            deadline = time.monotonic() + 5
            while True:
                assert broker.poll() is None, "Fixture broker exited"
                try:
                    with socket.create_connection(("127.0.0.1", port), timeout=.2):
                        break
                except OSError:
                    assert time.monotonic() < deadline, "Fixture broker unavailable"
                    time.sleep(.1)
            subscriber.connect("127.0.0.1", port, keepalive=10)
            subscriber.loop_start()
            deadline = time.monotonic() + 5
            while not subscriber.is_connected():
                assert time.monotonic() < deadline, "Fixture client unavailable"
                time.sleep(.05)
            subscriber.subscribe(topic, qos=1)
            assert subscribed.wait(5), "Fixture subscription unavailable"
            config = root / "relay.json"
            config.write_text(json.dumps({"sourceKind": "fixture", "host": "127.0.0.1", "port":port,
                "topic":topic, "clientId":"axonforge-fixture-relay", "unit":"m/s", "minIntervalSeconds":1}))
            config.chmod(0o600)
            command = [sys.executable, str(Path(__file__).with_name("mqtt_relay.py")), "--config", str(config)]
            stamp = dt.datetime.now(dt.timezone.utc)
            payload = envelope(12.5, "m/s", "uncertain", stamp, "fixture")
            subprocess.run(command, input=payload+"\n", text=True, check=True, timeout=15)
            assert received.wait(5)
            assert len(messages)==1
            expected = envelope(12.5, "m/s", "uncertain", stamp)
            assert messages[0] == (topic, expected.encode(), 1, False)
            bad = subprocess.run(command, input=payload.replace("uncertain","good")+"\n", text=True, timeout=15)
            assert bad.returncode != 0
            assert len(messages)==1
            print("Loopback MQTT relay: exact topic, QoS 1 receipt, no retention, explicit uncertain quality passed")
        finally:
            subscriber.disconnect()
            subscriber.loop_stop()
            broker.terminate()
            try:
                broker.wait(timeout=5)
            except subprocess.TimeoutExpired:
                broker.kill()
                broker.wait()


if __name__ == "__main__":
    main()
