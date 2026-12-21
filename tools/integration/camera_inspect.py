"""Operator-approved single-frame Linux V4L2 exposure inspection.

Frames remain in process memory. Only the explicitly requested result manifest
is emitted; a pass means exposure criteria met, not equipment/safety acceptance.
"""
import argparse
import datetime as dt
import hashlib
import json
import os
import re
import stat
import subprocess
import sys
import uuid

from mqtt_relay import private_bytes, strict_json

WIDTH, HEIGHT = 320, 240
PIXELS = WIDTH * HEIGHT
KEYS = {"device", "projectId", "profileRevision", "cameraId", "consentReference",
        "consentUntil", "maxDarkPercent", "maxBrightPercent", "captureAllowed"}


def now_utc():
    return dt.datetime.now(dt.timezone.utc)


def validate(config, now):
    if not isinstance(config, dict) or config.keys() != KEYS or config["captureAllowed"] is not True:
        raise ValueError("Explicit capture approval required")
    if not isinstance(config["device"], str) or not re.fullmatch(r"/dev/v4l/by-id/[A-Za-z0-9_.:+-]{1,160}", config["device"]):
        raise ValueError("Use an explicitly approved local V4L2 device")
    for key in ("projectId", "profileRevision"):
        if not isinstance(config[key], str) or uuid.UUID(config[key]).int == 0 or str(uuid.UUID(config[key])) != config[key]:
            raise ValueError("Exact project and profile revision required")
    for key in ("cameraId", "consentReference"):
        if not isinstance(config[key], str) or not re.fullmatch(r"[A-Za-z0-9_.:-]{1,64}", config[key]):
            raise ValueError("Bounded camera and consent references required")
    for key in ("maxDarkPercent", "maxBrightPercent"):
        if type(config[key]) is not int or not 0 <= config[key] <= 100:
            raise ValueError("Explicit exposure tolerance required")
    expiry = config["consentUntil"]
    if not isinstance(expiry, str) or not expiry.endswith("Z"):
        raise ValueError("Consent expiry must use UTC")
    expires = dt.datetime.fromisoformat(expiry[:-1] + "+00:00")
    if expires <= now or expires > now + dt.timedelta(days=30):
        raise ValueError("Consent expired or outside the 30-day approval window")
    return config


def capture(config):
    device = os.path.realpath(config["device"])
    if not re.fullmatch(r"/dev/video[0-9]{1,3}", device):
        raise ValueError("Unexpected camera device target")
    info = os.stat(device, follow_symlinks=False)
    if not stat.S_ISCHR(info.st_mode) or os.major(info.st_rdev) != 81:
        raise ValueError("Not a V4L2 character device")
    # Fixed executable/arguments; no URL, network transport, shell, image file or continuous video.
    cmd = ["/usr/bin/ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error",
           "-f", "video4linux2", "-video_size", "640x480", "-framerate", "5", "-i",
           device, "-frames:v", "1", "-an", "-vf", "scale=320:240",
           "-pix_fmt", "gray", "-f", "rawvideo", "pipe:1"]
    result = subprocess.run(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, timeout=10, check=True)
    if len(result.stdout) != PIXELS:
        raise ValueError("Invalid camera frame")
    return result.stdout


def inspect_pixels(frame, config, occurred):
    validate(config, occurred)
    if not isinstance(frame, bytes) or len(frame) != PIXELS:
        raise ValueError("Unexpected grayscale frame size")
    dark = sum(x <= 15 for x in frame)
    bright = sum(x >= 240 for x in frame)
    passed = dark * 100 <= config["maxDarkPercent"] * PIXELS and bright * 100 <= config["maxBrightPercent"] * PIXELS
    result_id = str(uuid.uuid4())
    return {
        "schemaVersion": 1, "resultKind": "inspection",
        "projectId": config["projectId"], "profileRevision": config["profileRevision"],
        "code": "camera-exposure-" + result_id, "name": "Camera exposure check",
        "externalResultId": result_id,
        "summary": (f"V4L2 gray {WIDTH}x{HEIGHT}; camera={config['cameraId']}; consent={config['consentReference']}; "
                    f"dark={dark}/{PIXELS} (limit {config['maxDarkPercent']}%); "
                    f"bright={bright}/{PIXELS} (limit {config['maxBrightPercent']}%); "
                    f"frame-sha256={hashlib.sha256(frame).hexdigest()}; "
                    "Exposure check only; no equipment defect/safety verdict; frame discarded."),
        "outcome": "pass" if passed else "fail",
        "occurredAt": occurred.isoformat(timespec="microseconds").replace("+00:00", "Z")
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", required=True, help="Private owner-approved local configuration")
    args = parser.parse_args()
    config = validate(strict_json(private_bytes(args.config, 8192)), now_utc())
    frame = capture(config)
    print(json.dumps(inspect_pixels(frame, config, now_utc()), separators=(",", ":")))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        print("Camera inspection stopped: " + type(error).__name__, file=sys.stderr)
        sys.exit(1)
