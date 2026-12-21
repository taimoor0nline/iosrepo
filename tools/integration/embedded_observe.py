"""Linux site-local passive AXF1 ADC serial observer; output is uncalibrated counts."""
import argparse
import binascii
import datetime as dt
import os
import re
import select
import stat
import sys
import termios
import time

from observation import envelope

BOARDS = ("esp32c3", "pico", "nucleo_f401re")
FRAME = re.compile(rb"AXF1,([a-z0-9_]+),(0|[1-9][0-9]{0,9}),(0|[1-9][0-9]{0,3}),([0-9A-F]{4})\n")


def decode(line, board, previous):
    if board not in BOARDS or len(line) > 64:
        raise ValueError("Invalid firmware source")
    match = FRAME.fullmatch(line)
    if not match or match[1].decode("ascii") != board:
        raise ValueError("Unexpected firmware frame")
    if binascii.crc_hqx(line.rsplit(b",", 1)[0], 0xffff) != int(match[4], 16):
        raise ValueError("Firmware checksum mismatch")
    sequence, raw = int(match[2]), int(match[3])
    if sequence > 0xffffffff or raw > 1023:
        raise ValueError("Invalid raw ADC counts or sequence")
    if previous is not None and sequence != (previous + 1) % 2**32:
        raise ValueError("Gap, repeat or restart; re-establish the approved session")
    return sequence, raw


def stream_frames(fd, board, limit, timeout, emit, utc=lambda: dt.datetime.now(dt.timezone.utc), *, source_kind="fixture"):
    previous = None
    pending = bytearray()
    deadline = time.monotonic() + timeout
    for _ in range(limit):
        while b"\n" not in pending:
            remaining = deadline - time.monotonic()
            if remaining <= 0 or not select.select([fd], [], [], remaining)[0]:
                raise ValueError("Firmware frame timed out")
            chunk = os.read(fd, 1)
            if not chunk:
                raise ValueError("Firmware disconnected")
            pending.extend(chunk)
            if len(pending) > 64:
                raise ValueError("Firmware frame too long")
        line = bytes(pending)
        pending.clear()
        previous, raw = decode(line, board, previous)
        emit(envelope(raw, "count", "uncertain", utc(), source_kind))
        deadline = time.monotonic() + timeout


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--device", required=True, help="Approved /dev/serial/by-id/ device")
    parser.add_argument("--board", required=True, choices=BOARDS)
    parser.add_argument("--source-kind", choices=("fixture", "measured"), default="fixture",
                        help="Use measured only on an approved physical source")
    parser.add_argument("--samples", type=int, default=60)
    args = parser.parse_args()
    if not args.device.startswith("/dev/serial/by-id/") or not re.fullmatch(r"[A-Za-z0-9_.:+-]+", args.device.rsplit("/", 1)[1]) or args.device.count("/") != 4 or not 1 <= args.samples <= 3600:
        parser.error("Use an exact approved serial-by-id path and bounded sample count")
    fd = os.open(args.device, os.O_RDONLY | os.O_NOCTTY | os.O_NONBLOCK)
    try:
        info = os.fstat(fd)
        # Linux CDC ACM and USB serial are the board interfaces supported here.
        if not stat.S_ISCHR(info.st_mode) or os.major(info.st_rdev) not in (166, 188) or not os.isatty(fd):
            raise ValueError("Expected a USB serial or CDC ACM character device")
        attrs = termios.tcgetattr(fd)
        attrs[0] = attrs[1] = attrs[3] = 0
        attrs[2] = termios.CLOCAL | termios.CREAD | termios.CS8
        attrs[4] = attrs[5] = termios.B115200
        attrs[6][termios.VMIN] = 1
        attrs[6][termios.VTIME] = 0
        termios.tcsetattr(fd, termios.TCSANOW, attrs)
        # AXF1 has no device timestamp. Never stamp a previously queued
        # buffer with the new session's receipt time.
        termios.tcflush(fd, termios.TCIFLUSH)
        # No write, DTR/RTS command, bootloader or firmware upload.
        stream_frames(fd, args.board, args.samples, 5, lambda line: print(line, flush=True),
                      source_kind=args.source_kind)
    finally:
        os.close(fd)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError) as error:
        print(f"Embedded observation stopped: {error}", file=sys.stderr)
        sys.exit(1)
