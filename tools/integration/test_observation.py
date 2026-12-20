import datetime as dt
import json
import unittest
from observation import envelope

NOW = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)


class ObservationTests(unittest.TestCase):
    def test_normalizes_without_upgrading_quality(self):
        self.assertEqual(json.loads(envelope(-1.25, "m/s", "uncertain", NOW)),
                         {"observedAt": "2026-01-01T00:00:00.000000Z",
                          "value": -1.25, "quality": "uncertain", "unit": "m/s"})

    def test_rejects_invalid_inputs(self):
        for args in [(True, "m", "good", NOW), (float("nan"), "m", "good", NOW),
                     (float("inf"), "m", "good", NOW), (0, "", "good", NOW),
                     (0, "m\n", "good", NOW), (0, "é" * 65, "good", NOW),
                     (0, "m", "verified", NOW), (0, "m", "good", NOW.replace(tzinfo=None)),
                     (0, "m", "good", NOW.astimezone(dt.timezone(dt.timedelta(hours=4))))]:
            with self.subTest(args=args), self.assertRaises(ValueError):
                envelope(*args)
