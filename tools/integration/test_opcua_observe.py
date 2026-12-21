import datetime as dt
import json
from types import SimpleNamespace as NS
import unittest

from opcua_observe import validate_config, normalize_value, namespace_index

NOW = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)
FIXTURE = {"sourceKind": "fixture", "endpoint": "opc.tcp://127.0.0.1:4840/fixture",
           "namespaceUri": "urn:example:fixture", "identifier": "temperature",
           "unit": "Cel", "minIntervalSeconds": 2, "maxSourceAgeSeconds": 10}
SECURITY = {"serverCertificateFile": "/private/server.der",
            "clientCertificateFile": "/private/client.der", "clientKeyFile": "/private/client.key.der",
            "credentialsFile": "/private/user.json", "serverApplicationUri": "urn:example:server",
            "clientApplicationUri": "urn:example:client"}


def value(raw=12.5, kind="Double", good=True, stamp=NOW):
    return NS(Value=NS(Value=raw, VariantType=NS(name=kind), is_array=isinstance(raw, list)),
              StatusCode=NS(is_good=lambda: good), SourceTimestamp=stamp)


class OpcUaTests(unittest.TestCase):
    def test_fixture_and_secure_measured_configuration(self):
        self.assertEqual(validate_config(FIXTURE), FIXTURE)
        measured = {**FIXTURE, "sourceKind": "measured", "endpoint": "opc.tcp://192.0.2.5:4840", "security": SECURITY}
        self.assertEqual(validate_config(measured), measured)
        with self.assertRaises(ValueError):
            validate_config({**measured, "endpoint": "opc.tcp://[::ffff:224.0.0.1]:4840"})
        self.assertEqual(validate_config({**FIXTURE, "security": SECURITY})["security"], SECURITY)
        for changes in ({"sourceKind": "measured"}, {"endpoint": "opc.tcp://192.0.2.5:4840"},
                        {"endpoint": "opc.tcp://user:password@127.0.0.1:4840"}, {"endpoint": "opc.tcp://localhost:4840"},
                        {"endpoint": "opc.tcp://127.0.0.1:4840/a?query=1"}, {"identifier": True},
                        {"identifier": -1}, {"identifier": "bad\n"}, {"identifier": "x"*257},
                        {"namespaceUri": "http://opcfoundation.org/UA/"}, {"minIntervalSeconds": 0},
                        {"maxSourceAgeSeconds": 0}, {"security": {}}, {"unexpected": "value"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                validate_config({**FIXTURE, **changes})

    def test_measured_security_requires_all_private_file_references(self):
        for changes in ({"serverCertificateFile": "relative.der"}, {"credentialsFile": ""},
                        {"clientApplicationUri": "bad\n"}, {"serverApplicationUri": "same"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                validate_config({**FIXTURE, "sourceKind": "measured", "security": {**SECURITY, **changes}})

    def test_namespace_uri_not_unstable_numeric_index(self):
        self.assertEqual(namespace_index(["http://opcfoundation.org/UA/", "urn:other", FIXTURE["namespaceUri"]], FIXTURE["namespaceUri"]), 2)
        for values in ([], [FIXTURE["namespaceUri"]], ["base", "foreign"], ["base", FIXTURE["namespaceUri"], FIXTURE["namespaceUri"]]):
            with self.assertRaises(ValueError):
                namespace_index(values, FIXTURE["namespaceUri"])

    def test_numeric_scalar_uses_receipt_time_without_quality_upgrade(self):
        result = json.loads(normalize_value(value(), FIXTURE, NOW))
        self.assertEqual(result, {"observedAt": "2026-01-01T00:00:00.000000Z", "value": 12.5,
                                  "quality": "uncertain", "unit": "Cel", "sourceKind": "fixture"})
        self.assertEqual(json.loads(normalize_value(value(42, "Int32", stamp=None), FIXTURE, NOW))["value"], 42)

    def test_measured_node_requires_a_fresh_source_time_and_marks_local_provenance(self):
        measured = {**FIXTURE, "sourceKind": "measured", "security": SECURITY}
        with self.assertRaises(ValueError):
            normalize_value(value(stamp=None), measured, NOW)
        source = NOW - dt.timedelta(seconds=2)
        self.assertEqual(json.loads(normalize_value(value(stamp=source), measured, NOW))["sourceKind"], "measured")
        self.assertIsNone(normalize_value(value(stamp=source), measured, NOW, previous_source=source))
        with self.assertRaises(ValueError):
            normalize_value(value(stamp=source), measured, NOW, previous_source=NOW)

    def test_rejects_non_scalar_bad_stale_and_lossy_values(self):
        for bad in (value(True, "Boolean"), value(1, "Boolean"), value([1], "Double"),
                    value(float("nan")), value(float("inf")), value(2**53+1, "UInt64"),
                    value(12, "String"), value(good=False),
                    value(stamp=NOW-dt.timedelta(seconds=11)),
                    value(stamp=NOW+dt.timedelta(seconds=2)), value(stamp=NOW.replace(tzinfo=None))):
            with self.subTest(raw=bad), self.assertRaises(ValueError):
                normalize_value(bad, FIXTURE, NOW)
