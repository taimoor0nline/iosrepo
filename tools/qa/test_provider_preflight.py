import io
import json
import unittest
from provider_preflight import origin, read_token, response_object, run_checks, valid_catalog


class PreflightTests(unittest.TestCase):
    def test_origin_and_token_boundary(self):
        self.assertEqual(origin("https://staging.example.invalid/"), "https://staging.example.invalid")
        for url in ("http://staging.example.invalid", "https://a:b@staging.example.invalid",
                    "https://staging.example.invalid:65536", "https://@staging.example.invalid",
                    "https://staging.example.invalid/path", "https://staging.example.invalid/?x=1"):
            with self.subTest(url=url), self.assertRaises(ValueError):
                origin(url)
        self.assertEqual(read_token(io.StringIO("a" * 48 + "\n")), "a" * 48)
        with self.assertRaises(ValueError):
            read_token(io.StringIO("bad token"))

    def test_ambiguous_results_and_incomplete_catalog_cannot_clear_preflight(self):
        with self.assertRaises(ValueError):
            json.loads('{"usage":{"expired":1,"expired":0}}', object_pairs_hook=response_object)
        catalog = {"page": 1, "pageSize": 10, "totalCount": 1, "items": [{"id": "demo"}]}
        self.assertFalse(valid_catalog(catalog))
        catalog["items"][0]["sourceKind"] = "external-simulation"
        self.assertTrue(valid_catalog(catalog))

    def test_scope_failure_prevents_provider_calls(self):
        paths = []
        def get(path):
            paths.append(path)
            return {"organizationId": "different", "workspaceId": "workspace"}
        with self.assertRaises(ValueError):
            run_checks(get, "org", "workspace", "axonforge.capture")
        self.assertEqual(paths, ["workspace/context"])

    def test_fixture_settings_never_claim_live_acceptance(self):
        fixtures = {
            "workspace/context": {"organizationId": "org", "workspaceId": "workspace"},
            "workspace/commercial-status": {"state": "active", "featureCode": "axonforge.capture"},
            "workspace/commercial-directory": {"state": "verified"},
            "workspace/usage-delivery": {"state": "enabled", "metricCode": "axonforge.capture",
                                         "expired": 0, "pending": 1, "accepted": 2, "mappingConflict": 0},
            "integrations/simvora/capabilities": {"state": "available", "catalogEnabled": True},
            "integrations/simvora/catalog?page=1&pageSize=10": {"items": [], "page": 1, "pageSize": 10, "totalCount": 0},
            "email/settings": {"enabled": True, "sender": "fixture@example.invalid"}
        }
        r = run_checks(fixtures.__getitem__, "org", "workspace", "axonforge.capture")
        self.assertTrue(all(r["checks"].values()))
        self.assertEqual(r["liveSsoAcceptance"], "not-tested")
        self.assertEqual(r["smtpDelivery"], "not-tested")
        self.assertNotIn("fixture@example.invalid", str(r))
        usage = fixtures["workspace/usage-delivery"]
        for field, value in (("mappingConflict", 1), ("expired", 1), ("pending", False),
                             ("accepted", -1), ("metricCode", "other.product")):
            with self.subTest(field=field):
                fixtures["workspace/usage-delivery"] = {**usage, field: value}
                self.assertFalse(all(run_checks(fixtures.__getitem__, "org", "workspace", "axonforge.capture")["checks"].values()))
        fixtures["workspace/usage-delivery"] = usage
        catalog = fixtures["integrations/simvora/catalog?page=1&pageSize=10"]
        for field, value in (("page", True), ("totalCount", 1), ("items", [None])):
            with self.subTest(field=field):
                fixtures["integrations/simvora/catalog?page=1&pageSize=10"] = {**catalog, field: value}
                self.assertFalse(run_checks(fixtures.__getitem__, "org", "workspace", "axonforge.capture")["checks"]["simulationCatalog"])
        fixtures["integrations/simvora/capabilities"] = {"state": "not-entitled", "catalogEnabled": False}
        del fixtures["integrations/simvora/catalog?page=1&pageSize=10"]
        self.assertFalse(run_checks(fixtures.__getitem__, "org", "workspace", "axonforge.capture")["checks"]["simulationCatalog"])
