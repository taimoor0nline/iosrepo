"""Synthetic INT-13/14 replay. Run python3 tests/embedded/test_firmware_replay.py -v
on a Linux host with Python 3 and a C++11 compiler. No board or vendor SDK is used.
"""
import configparser
import datetime as dt
import json
import os
from pathlib import Path
import shlex
import subprocess
import sys
import tempfile
import tty
import unittest

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
FIRMWARE = ROOT / "firmware/observer"
sys.path.insert(0, str(ROOT / "tools/integration"))
from embedded_observe import decode, stream_frames


def generate(board):
    # Exercise the same setup(), loop(), pin selection and board label as the build.
    config = configparser.ConfigParser()
    config.read(FIRMWARE / "platformio.ini")
    with tempfile.TemporaryDirectory() as directory:
        executable = Path(directory) / "replay"
        subprocess.run([
            os.environ.get("CXX", "g++"), "-std=c++11", "-Wall", "-Wextra", "-Werror",
            *shlex.split(os.environ.get("CXXFLAGS", "")), "-UNDEBUG",
            *shlex.split(config[f"env:{board}"]["build_flags"]),
            "-I", HERE / "host", "-I", FIRMWARE / "src",
            HERE / "host/replay.cpp", "-o", executable,
        ], check=True, timeout=60)
        return subprocess.check_output([executable], timeout=10).splitlines(keepends=True)


class FirmwareReplay(unittest.TestCase):
    def test_int13_esp32c3(self):
        self.replay("esp32c3")

    def test_int14_pico(self):
        self.replay("pico")

    def test_int14_nucleo(self):
        self.replay("nucleo_f401re")

    def replay(self, board):
        lines = generate(board)
        self.assertEqual(len(lines), 1024)
        # Start 512 samples before uint32 rollover and check every sequence.
        previous = None
        for raw, line in enumerate(lines):
            sequence, value = decode(line, board, previous)
            self.assertEqual((sequence, value), ((raw - 512) % 2**32, raw))
            previous = sequence

        samples = []
        now = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)
        reader, writer = os.openpty()
        try:
            tty.setraw(writer)
            # Fit the terminal buffer and roll over within a single read session.
            for first in range(0, len(lines), 31):
                batch = lines[first:first + 31]
                packet = b"".join(batch)
                self.assertEqual(os.write(writer, packet), len(packet))
                stream_frames(reader, board, len(batch), 2, samples.append, lambda: now)
        finally:
            os.close(writer)
            os.close(reader)
        self.assertEqual(len(samples), 1024)
        for raw, line in enumerate(samples):
            self.assertEqual(json.loads(line), {
                "value": raw, "unit": "count", "quality": "uncertain",
                "sourceKind": "fixture", "observedAt": "2026-01-01T00:00:00.000000Z",
            })

        corrupt = lines[1].replace(b",1,", b",2,")
        for name, data, message in [
            ("gap", lines[0] + lines[2], "Gap"),
            ("duplicate", lines[0] * 2, "repeat"),
            ("bad CRC", corrupt, "checksum"),
            ("oversize", b"x" * 65, "too long"),
            ("timeout", b"", "timed out"),
            ("disconnect", None, "disconnected"),
        ]:
            with self.subTest(board=board, failure=name):
                emitted = []
                reader, writer = os.pipe()
                try:
                    if data is None:
                        os.close(writer)
                    else:
                        os.write(writer, data)
                    with self.assertRaisesRegex(ValueError, message):
                        stream_frames(reader, board, 2, 0.25, emitted.append)
                    self.assertEqual(len(emitted), 1 if name in ("gap", "duplicate") else 0)
                finally:
                    if data is not None:
                        os.close(writer)
                    os.close(reader)


if __name__ == "__main__":
    unittest.main()
