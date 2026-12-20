import io
import unittest
from provider_preflight import origin, read_token, run_checks


class PreflightTests(unittest.TestCase):
    def test_origin_and_token_boundary(self):
        self.assertEqual(origin("https://staging.example.invalid/"), "https://staging.example.invalid")
        for url in ("http://staging.example.invalid", "https://a:b@staging.example.invalid",
                    "https://staging.example.invalid/path", "https://staging.example.invalid/?x=1"):
            with self.subTest(url=url), self.assertRaises(ValueError):
                origin(url)
        self.assertEqual(read_token(io.StringIO("a" * 48 + "\n")), "a" * 48)
        with self.assertRaises(ValueError):
            read_token(io.StringIO("bad token"))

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
            "workspace/usage-delivery": {"state": "enabled"},
            "integrations/simvora/capabilities": {"state": "available", "catalogEnabled": True},
            "integrations/simvora/catalog?page=1&pageSize=10": {"items": [], "page": 1, "pageSize": 10},
            "email/settings": {"enabled": True, "sender": "fixture@example.invalid"}
        }
        r = run_checks(fixtures.__getitem__, "org", "workspace", "axonforge.capture")
        self.assertTrue(all(r["checks"].values()))
        self.assertEqual(r["liveSsoAcceptance"], "not-tested")
        self.assertEqual(r["smtpDelivery"], "not-tested")
        self.assertNotIn("fixture@example.invalid", str(r))
        fixtures["integrations/simvora/capabilities"] = {"state": "not-entitled", "catalogEnabled": False}
        del fixtures["integrations/simvora/catalog?page=1&pageSize=10"]
        self.assertFalse(run_checks(fixtures.__getitem__, "org", "workspace", "axonforge.capture")["checks"]["simulationCatalog"])
