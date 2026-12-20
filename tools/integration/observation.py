"""Normalize a locally received scalar for the existing read-only MQTT gateway.
No device or broker connections; callers own authorization, source and transport.
"""
import datetime as dt
import json
import math


def envelope(value, unit, quality, received_at):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value):
        raise ValueError("A finite scalar is required")
    if not isinstance(unit, str) or not unit.strip() or len(unit.encode("utf-8")) > 128 or any(not c.isprintable() for c in unit):
        raise ValueError("An approved unit is required")
    if quality not in ("good", "uncertain", "bad"):
        raise ValueError("Explicit quality is required")
    if not isinstance(received_at, dt.datetime) or received_at.utcoffset() != dt.timedelta(0):
        raise ValueError("An explicit UTC timestamp is required")
    result = json.dumps({
        "observedAt": received_at.isoformat(timespec="microseconds").replace("+00:00", "Z"),
        "value": value, "quality": quality, "unit": unit
    }, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
    if len(result.encode("utf-8")) > 1024:
        raise ValueError("Envelope exceeds broker limit")
    return result
