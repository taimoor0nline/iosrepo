import datetime as dt
import io
import json
import os
import unittest
from unittest.mock import Mock, patch

import camera_inspect as camera
import embedded_observe as embedded
from observation import envelope
import ros2_observe as ros

NOW = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)
CAMERA = {"device": "/dev/v4l/by-id/usb-reference-camera-video-index0",
          "projectId": "11111111-1111-1111-1111-111111111111",
          "profileRevision": "22222222-2222-2222-2222-222222222222",
          "cameraId": "camera-1", "consentReference": "approval-1",
          "consentUntil": "2026-01-02T00:00:00Z", "captureAllowed": True,
          "maxDarkPercent": 10, "maxBrightPercent": 10}


class ObservationTests(unittest.TestCase):
    def test_local_provenance_and_exact_unit_before_mqtt(self):
        for origin in ("measured", "fixture"):
            sample = json.loads(envelope(0, "count", "uncertain", NOW, source_kind=origin))
            self.assertEqual(sample["sourceKind"], origin)
        for unit, value, origin in [("count", 1, "unknown"), (" count", 1, "fixture"),
                                    ("m/s", 2**53 + 1, "fixture"), ("m/s", 10**500, "measured")]:
            with self.subTest(unit=unit, value=value, origin=origin), self.assertRaises(ValueError):
                envelope(value, unit, "uncertain", NOW, source_kind=origin)

    def test_ros_watchdog_does_not_refresh_on_invalid_samples(self):
        observed = io.StringIO()
        fake_clock = iter((1, 1, 1.5, 2.1, 3))
        values = iter((1.25, float("nan"), float("inf")))
        waits = []
        def process(receive, wait):
            waits.append(wait)
            receive(Mock(data=next(values)))
        with patch("sys.stdout", observed), patch("sys.stderr", io.StringIO()), self.assertRaises(TimeoutError):
            ros.watch(process, "m/s", "fixture", 1, clock=lambda: next(fake_clock))
        self.assertEqual("fixture", json.loads(observed.getvalue())["sourceKind"])
        self.assertAlmostEqual(0.4, waits[-1])

    def test_serial_startup_discards_queued_bytes_before_reading(self):
        operations = []
        with patch("embedded_observe.sys.argv", ["observer", "--device", "/dev/serial/by-id/device01",
                                                "--board", "pico", "--source-kind", "measured"]), \
                patch("embedded_observe.os.open", return_value=12), \
                patch("embedded_observe.os.close"), \
                patch("embedded_observe.os.fstat", return_value=Mock(st_mode=0o020600, st_rdev=os.makedev(166, 1))), \
                patch("embedded_observe.os.isatty", return_value=True), \
                patch("embedded_observe.termios.tcgetattr", return_value=[0] * 6 + [[0] * 32]), \
                patch("embedded_observe.termios.tcsetattr", side_effect=lambda *a: operations.append("configured")), \
                patch("embedded_observe.termios.tcflush", side_effect=lambda *a: operations.append("flushed")), \
                patch("embedded_observe.stream_frames", side_effect=lambda *a, **kw: operations.append(kw["source_kind"])):
            embedded.main()
        self.assertEqual(["configured", "flushed", "measured"], operations)

    def test_non_serial_tty_cannot_be_opened_as_a_reference_board(self):
        with patch("embedded_observe.sys.argv", ["observer", "--device", "/dev/serial/by-id/device01",
                                                "--board", "pico"]), \
                patch("embedded_observe.os.open", return_value=12), \
                patch("embedded_observe.os.close"), \
                patch("embedded_observe.os.fstat", return_value=Mock(st_mode=0o020600, st_rdev=os.makedev(136, 1))), \
                patch("embedded_observe.os.isatty", return_value=True), \
                patch("embedded_observe.termios.tcgetattr") as attrs, \
                patch("embedded_observe.termios.tcsetattr"), patch("embedded_observe.stream_frames"):
            with self.assertRaises(ValueError):
                embedded.main()
            attrs.assert_not_called()


class CaptureTests(unittest.TestCase):
    def test_capture_requires_enough_consent_before_opening_device(self):
        with patch("camera_inspect.os.path.realpath") as resolve, patch("camera_inspect.now_utc", return_value=NOW):
            for changes in ({"captureAllowed": False}, {"consentUntil": "2026-01-01T00:00:05Z"},
                            {"consentUntil": "2026-01-02Z"}, {"consentUntil": "2026-01-01T00:00:30+01:00Z"}):
                with self.subTest(changes=changes), self.assertRaises(ValueError):
                    camera.capture(CAMERA | changes)
            resolve.assert_not_called()


if __name__ == "__main__":
    unittest.main()
