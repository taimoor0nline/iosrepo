import binascii
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch, Mock

from camera_inspect import PIXELS, capture, inspect_pixels, validate
from embedded_observe import decode, stream_frames

NOW = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)


def frame(board="pico", seq=0, raw=12):
    prefix = f"AXF1,{board},{seq},{raw}".encode()
    return prefix + f",{binascii.crc_hqx(prefix, 0xffff):04X}\n".encode()


class EmbeddedTests(unittest.TestCase):
    def test_frame_rejects_wrong_board_checksum_out_of_range_and_sequence(self):
        self.assertEqual((0, 12), decode(frame(), "pico", None))
        self.assertEqual((0, 12), decode(frame(), "pico", 0xffffffff))
        for line, board, previous in [(frame(), "esp32c3", None),
                                      (frame(raw=1024), "pico", None),
                                      (frame(seq=2**32), "pico", None),
                                      (frame(seq=2), "pico", 0),
                                      (frame(), "pico", 0),
                                      (frame()[:-3] + b"zz\n", "pico", None)]:
            with self.subTest(line=line), self.assertRaises(ValueError):
                decode(line, board, previous)

    def test_reader_uses_receipt_time_and_uncertain_counts(self):
        reader, writer = os.pipe()
        try:
            os.write(writer, frame() + frame(seq=1, raw=1023))
            values = []
            stream_frames(reader, "pico", 2, 1, lambda line: values.append(json.loads(line)), lambda: NOW)
            self.assertEqual([12, 1023], [v["value"] for v in values])
            self.assertTrue(all(v["unit"] == "count" and v["quality"] == "uncertain" and v["observedAt"].endswith("Z") for v in values))
        finally:
            os.close(reader)
            os.close(writer)

    @unittest.skipUnless(shutil.which("g++"), "C++ host compiler required")
    def test_firmware_wire_format_matches_decoder(self):
        include = Path(__file__).resolve().parents[2] / "firmware/observer/src"
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / "fixture.cpp"
            source.write_text('#include "frame.h"\n#include <cstdio>\nint main(){char b[64];int n=observation_frame(b,sizeof(b),"nucleo_f401re",4294967295u,1023);if(n<=0)return 1;fwrite(b,1,n,stdout);}\n')
            executable = Path(directory) / "fixture"
            subprocess.run(["g++", "-std=c++11", "-Wall", "-Wextra", "-Werror", "-I", str(include), str(source), "-o", str(executable)], check=True)
            line = subprocess.check_output([str(executable)])
            self.assertEqual((0xffffffff, 1023), decode(line, "nucleo_f401re", None))


class CameraTests(unittest.TestCase):
    def config(self):
        return {"device": "/dev/v4l/by-id/usb-reference-camera-video-index0",
                "projectId": "11111111-1111-1111-1111-111111111111",
                "profileRevision": "22222222-2222-2222-2222-222222222222",
                "cameraId": "camera-1", "consentReference": "approval-1",
                "consentUntil": "2026-01-02T00:00:00Z", "captureAllowed": True,
                "maxDarkPercent": 10, "maxBrightPercent": 10}

    def test_manifest_contains_only_exposure_result_and_frame_digest(self):
        config = self.config()
        frame = bytes([128]) * PIXELS
        result = inspect_pixels(frame, config, NOW)
        self.assertEqual("pass", result["outcome"])
        self.assertEqual("inspection", result["resultKind"])
        self.assertEqual(config["profileRevision"], result["profileRevision"])
        self.assertIn(hashlib.sha256(frame).hexdigest(), result["summary"])
        self.assertLessEqual(len(result["summary"]), 500)
        self.assertIn("no equipment defect/safety verdict", result["summary"])
        self.assertEqual("fail", inspect_pixels(bytes(PIXELS), config, NOW)["outcome"])
        with self.assertRaises(ValueError):
            inspect_pixels(b"x", config, NOW)

    def test_camera_capture_uses_exact_local_device_and_no_image_file(self):
        config = self.config()
        camera = "/dev/video3"
        info = Mock(st_mode=0o020600, st_rdev=os.makedev(81, 3), st_dev=4, st_ino=8)
        with patch("camera_inspect.now_utc", return_value=NOW), \
                patch("camera_inspect.os.path.realpath", return_value=camera), \
                patch("camera_inspect.os.open", return_value=17) as opened, \
                patch("camera_inspect.os.close") as closed, \
                patch("camera_inspect.os.fstat", return_value=info), \
                patch("camera_inspect.os.stat", return_value=info) as current, \
                patch("camera_inspect.subprocess.run", return_value=Mock(stdout=bytes(PIXELS))) as run:
            self.assertEqual(len(capture(config)), PIXELS)
            command = run.call_args.args[0]
            self.assertEqual("/usr/bin/ffmpeg", command[0])
            opened.assert_called_once_with(camera, os.O_PATH | os.O_NOFOLLOW)
            closed.assert_called_once_with(17)
            self.assertEqual("/proc/self/fd/17", command[command.index("-i") + 1])
            self.assertEqual((17,), run.call_args.kwargs["pass_fds"])
            self.assertEqual("1", command[command.index("-frames:v") + 1])
            self.assertEqual("pipe:1", command[-1])
            self.assertEqual(10, run.call_args.kwargs["timeout"])
            run.return_value = Mock(stdout=b"short")
            with self.assertRaises(ValueError):
                capture(config)
            current.return_value = Mock(st_dev=4, st_ino=9)
            with self.assertRaises(ValueError):
                capture(config)
            self.assertEqual(run.call_count, 2)

    def test_consent_device_and_scope_fail_closed(self):
        for changes in ({"captureAllowed": False}, {"device": "/dev/video0"},
                        {"device": "https://camera.invalid"}, {"consentUntil": "2025-12-31T00:00:00Z"},
                        {"maxDarkPercent": -1}, {"profileRevision": "invalid"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                validate(self.config() | changes, NOW)


if __name__ == "__main__":
    unittest.main()
