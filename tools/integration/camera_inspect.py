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
CAPTURE_SECONDS = 10
KEYS = {"device", "projectId", "profileRevision", "cameraId", "consentReference",
        "consentUntil", "maxDarkPercent", "maxBrightPercent", "captureAllowed"}


def now_utc():
    return dt.datetime.now(dt.timezone.utc)


def utc_timestamp(value):
    if not isinstance(value, str) or not re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,6})?Z", value):
        raise ValueError("An explicit UTC instant is required")
    return dt.datetime.fromisoformat(value[:-1] + "+00:00")


def validate(config, now, minimum_remaining=0):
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
    expires = utc_timestamp(config["consentUntil"])
    if expires <= now + dt.timedelta(seconds=minimum_remaining) or expires > now + dt.timedelta(days=30):
        raise ValueError("Consent expired or outside the 30-day approval window")
    return config


def capture(config):
    validate(config, now_utc(), CAPTURE_SECONDS)
    device = os.path.realpath(config["device"])
    if not re.fullmatch(r"/dev/video[0-9]{1,3}", device):
        raise ValueError("Unexpected camera device target")
    # Pin the inspected device node across exec. A later path replacement
    # cannot redirect ffmpeg to a different local file.
    fd = os.open(device, os.O_PATH | os.O_NOFOLLOW)
    try:
        info = os.fstat(fd)
        if (not stat.S_ISCHR(info.st_mode) or os.major(info.st_rdev) != 81
                or not os.path.samestat(info, os.stat(config["device"]))):
            raise ValueError("Approved V4L2 device changed or unavailable")
        cmd = ["/usr/bin/ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error",
               "-f", "video4linux2", "-video_size", "640x480", "-framerate", "5", "-i",
               f"/proc/self/fd/{fd}", "-frames:v", "1", "-an", "-vf", "scale=320:240",
               "-pix_fmt", "gray", "-f", "rawvideo", "pipe:1"]
        validate(config, now_utc(), CAPTURE_SECONDS)
        result = subprocess.run(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                                stderr=subprocess.DEVNULL, timeout=CAPTURE_SECONDS, check=True,
                                pass_fds=(fd,), env={"LC_ALL": "C"})
    finally:
        os.close(fd)
    validate(config, now_utc())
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
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--config", required=True, help="Private owner-approved local configuration")
    parser.add_argument("--selection", help="Private qualified release manifest with a local camera binding")
    args = parser.parse_args()
    config_bytes = private_bytes(args.config, 8192)
    config = validate(strict_json(config_bytes), now_utc())
    if args.selection:
        from vision_release import selection
        selection_bytes = private_bytes(args.selection, 8192)
        selected = selection(selection_bytes, now_utc(), camera_bytes=config_bytes)
        if utc_timestamp(selected["validUntil"]) <= now_utc() + dt.timedelta(seconds=CAPTURE_SECONDS):
            raise ValueError("Insufficient qualified release validity for capture")
    frame = capture(config)
    occurred = now_utc()
    if args.selection:
        selection(selection_bytes, occurred, camera_bytes=config_bytes)
    manifest = inspect_pixels(frame, config, occurred)
    if args.selection:
        manifest["summary"] += f" Rev={selected['revision']}; selection={hashlib.sha256(selection_bytes).hexdigest()}."
    print(json.dumps(manifest, separators=(",", ":")))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.SubprocessError, RecursionError) as error:
        print("Camera inspection stopped: " + type(error).__name__, file=sys.stderr)
        sys.exit(1)
