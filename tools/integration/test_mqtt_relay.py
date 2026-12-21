import datetime as dt
import io
import json
import os
from pathlib import Path
import tempfile
import unittest

from mqtt_relay import normalize, private_bytes, relay, validate_config
from observation import envelope

NOW = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)
CONFIG = {"sourceKind": "fixture", "host": "127.0.0.1", "port": 1883,
          "topic": "site/fixture/scalar", "clientId": "fixture", "unit": "m/s", "minIntervalSeconds": 1}


class RelayTests(unittest.TestCase):
    def test_config_rejects_wildcards_and_unsecured_provenance(self):
        self.assertEqual(validate_config(dict(CONFIG)), CONFIG)
        for changes in ({"topic": "site/#"}, {"topic": "$SYS"}, {"topic": "site/+"},
                        {"host": "192.0.2.1"}, {"sourceKind": "measured"},
                        {"port": True}, {"minIntervalSeconds": 0}, {"caFile": "/tmp/ca"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                validate_config({**CONFIG, **changes})
        measured = {**CONFIG, "sourceKind": "measured", "caFile": "/private/ca", "credentialsFile": "/private/user"}
        for host in ("::ffff:224.1.2.3", "255.255.255.255", "fe80::1%other"):
            with self.subTest(host=host), self.assertRaises(ValueError):
                validate_config({**measured, "host": host})

    def test_private_files_reject_links_and_public_access(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "config"
            path.write_bytes(b"abc")
            path.chmod(0o600)
            self.assertEqual(private_bytes(str(path), 3), b"abc")
            path.chmod(0o644)
            with self.assertRaises(ValueError):
                private_bytes(str(path), 3)
            link = Path(tmp) / "link"
            link.symlink_to(path)
            with self.assertRaises(OSError):
                private_bytes(str(link), 3)

    def test_receipt_time_unit_and_quality_limited(self):
        raw = envelope(2.0, "m/s", "uncertain", NOW).encode()
        self.assertEqual(normalize(raw, "m/s", NOW), raw.decode())
        for bad in (raw.replace(b"uncertain", b"good"), raw.replace(b"m/s", b"m"),
                    raw.replace(b"01T00", b"01 00"), raw.replace(b".000000Z", b".0000001Z"),
                    raw.replace(b'"value":2.0', b'"value":2.0,"value":4'),
                    raw.replace(b"2.0", b"NaN"), raw + b"x", b"x" * 1025):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                normalize(bad, "m/s", NOW)
        with self.assertRaises(ValueError):
            normalize(raw, "m/s", NOW + dt.timedelta(seconds=6))

    def test_local_provenance_is_bound_before_emitting_the_existing_broker_contract(self):
        observed = envelope(12.5, "m/s", "uncertain", NOW)
        for kind in ("fixture", "measured"):
            config = {**CONFIG, "sourceKind": kind}
            def forward(tag):
                pipe = envelope(12.5, "m/s", "uncertain", NOW, tag)
                output = []
                relay(io.BytesIO((pipe + "\n").encode()), config, output.append, utc=lambda: NOW)
                return output
            self.assertEqual(forward(kind), [observed])
            with self.assertRaises(ValueError):
                forward("measured" if kind == "fixture" else "fixture")
            if kind == "measured":
                with self.assertRaises(ValueError):
                    forward(None)

    def test_delayed_duplicate_cannot_be_published_as_fresh(self):
        raw = (envelope(2, "m/s", "uncertain", NOW, "fixture") + "\n").encode()
        output = []
        clock = iter([0, 0, 1.2, 1.2])
        relay(io.BytesIO(raw * 2), CONFIG, output.append, clock=lambda: next(clock), utc=lambda: NOW)
        self.assertEqual(len(output), 1)

    def test_throttles_and_stops_on_bad_input(self):
        raw = (envelope(2, "m/s", "uncertain", NOW) + "\n").encode()
        fresh = (envelope(3, "m/s", "uncertain", NOW + dt.timedelta(seconds=1)) + "\n").encode()
        output = []
        clock = iter([0, 0, 0.2, 1.2, 1.2])
        relay(io.BytesIO(raw * 2 + fresh), CONFIG, output.append, clock=lambda: next(clock), utc=lambda: NOW)
        self.assertEqual(len(output), 2)
        with self.assertRaises(ValueError):
            relay(io.BytesIO(raw[:-1]), CONFIG, output.append, utc=lambda: NOW)
