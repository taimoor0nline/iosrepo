"""Normalize a locally received scalar for the existing read-only MQTT gateway.
No device or broker connections; callers own authorization, source and transport.
"""
import datetime as dt
import json
import math


def envelope(value, unit, quality, received_at, source_kind=None):
    # The edge client parses the JSON scalar as binary64.
    if type(value) not in (int, float) or (type(value) is int and abs(value) > 2**53) or not math.isfinite(value):
        raise ValueError("A finite scalar is required")
    if not isinstance(unit, str) or not unit or unit.strip() != unit or len(unit.encode("utf-8")) > 128 or any(not c.isprintable() for c in unit):
        raise ValueError("An approved unit is required")
    if quality not in ("good", "uncertain", "bad"):
        raise ValueError("Explicit quality is required")
    if not isinstance(received_at, dt.datetime) or received_at.utcoffset() != dt.timedelta(0):
        raise ValueError("An explicit UTC timestamp is required")
    sample = {
        "observedAt": received_at.isoformat(timespec="microseconds").replace("+00:00", "Z"),
        "value": value, "quality": quality, "unit": unit
    }
    if source_kind is not None:
        if source_kind not in ("fixture", "measured"):
            raise ValueError("Unknown local source provenance")
        sample["sourceKind"] = source_kind
    result = json.dumps(sample, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
    if len(result.encode("utf-8")) > 1024:
        raise ValueError("Envelope exceeds broker limit")
    return result
