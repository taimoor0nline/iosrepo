"""Convert a private UTF-8 OEM mapping sheet to an unapproved registry import, offline."""
import csv
from decimal import Decimal, InvalidOperation
import io
import json
import os
import re
import sys
import tempfile

from mqtt_relay import private_bytes
from oem_check import Mismatch, PrivateParser, check_registers, parse, require

COLUMNS = "kind,key,label,unit,type,value,protocol,sourceRef,settings".split(",")
CREDENTIALS = {"password", "secret", "token", "accesstoken", "refreshtoken", "apikey", "privatekey",
               "credential", "credentials", "connectionstring", "authorization"}


def check_key(key):
    require(re.sub("[^a-zA-Z0-9]", "", key).lower() not in CREDENTIALS, "Remove credential fields")


def check_json(value, depth=1):
    if isinstance(value, str):
        value.encode("utf-8")  # Reject unpaired surrogates in JSON escape sequences.
    if not isinstance(value, (dict, list)):
        return
    require(depth <= 8, "JSON exceeds eight levels")
    if isinstance(value, dict):
        for key in value:
            key.encode("utf-8")
            check_key(key)
        value = value.values()
    for child in value:
        check_json(child, depth + 1)


def length(value):
    # Registry limits are measured in UTF-16 code units.
    return len(value.encode("utf-16-le")) // 2


def check_name(value, limit, field):
    require(value and value.strip() == value and length(value) <= limit
            and not re.search(r"[\x00-\x1f\x7f-\x9f]", value), f"Invalid {field}")


def add_row(row, data, keys, sources):
    require(len(row) == len(COLUMNS), "Expected nine columns")
    kind, key, label, unit, field_type, value, protocol, source, settings = row
    require(kind in ("parameter", "signal"), "Expected parameter or signal")
    require(len(data[kind + "s"]) < 128, "Too many entries of this kind")
    require(re.fullmatch(r"[A-Za-z][A-Za-z0-9_.-]{0,63}", key) and key.lower() not in keys,
            "Invalid or duplicate key")
    check_key(key)
    keys.add(key.lower())
    check_name(label, 120, "label")
    if unit or kind == "signal":
        check_name(unit, 32, "unit")
    if kind == "parameter":
        require(not protocol and not source and not settings, "Unexpected signal columns")
        require(field_type in ("text", "number", "boolean", "json") and value.strip() and "\0" not in value
                and length(value) <= 4096, "Invalid parameter type or value")
        if field_type == "boolean":
            require(value in ("true", "false"), "Expected true or false")
        elif field_type == "number":
            require(type(parse(value)) in (int, Decimal), "Expected a decimal number")
        elif field_type == "json":
            check_json(parse(value))
        data["parameters"].append(dict(key=key, label=label, unit=unit or None, type=field_type, value=value))
    else:
        require(not field_type and not value, "Unexpected parameter columns")
        require(re.fullmatch(r"[A-Za-z][A-Za-z0-9_.-]{0,39}", protocol), "Invalid protocol")
        check_name(source, 120, "source reference")
        require((protocol.lower(), source) not in sources, "Duplicate protocol and source reference")
        sources.add((protocol.lower(), source))
        require(length(settings) <= 4096, "Settings exceed 4096 characters")
        obj = parse(settings)
        require(isinstance(obj, dict), "Settings must be a JSON object")
        check_json(obj)
        if protocol.lower() == "modbus-tcp":
            require(protocol == "modbus-tcp" and re.fullmatch(r"[A-Za-z0-9_.-]+", source),
                    "Use modbus-tcp and a connector-compatible source reference")
            check_registers(obj)
        data["signals"].append(dict(key=key, label=label, unit=unit, protocol=protocol,
                                    sourceRef=source, settings=settings))


def convert(raw):
    rows = csv.reader(io.StringIO(raw.decode("utf-8-sig"), newline=""), strict=True)
    data = {"parameters": [], "signals": []}
    keys, sources = set(), set()
    try:
        require(next(rows, None) == COLUMNS, "Expected the OEM sheet header")
        for row in rows:
            add_row(row, data, keys, sources)
    except Mismatch as exc:
        raise Mismatch(f"Line {rows.line_num}. {exc}") from None
    except (csv.Error, ValueError, RecursionError, InvalidOperation):
        raise Mismatch(f"Line {rows.line_num}. Check CSV quoting and JSON values") from None
    require(keys, "Supply at least one parameter or signal")
    # System.Text.Json escapes non-ASCII and HTML-sensitive characters. Budget for
    # that encoding while keeping original decimal and JSON strings unchanged.
    encoded = json.dumps(data, ensure_ascii=True, separators=(",", ":"))
    extra = sum(4 * value.count('"') + 5 * len(re.findall(r"[&'<>+`]", value))
                for entries in data.values() for entry in entries for value in entry.values() if value)
    require(len(encoded) + extra <= 65536, "Configuration exceeds 64 KiB")
    return encoded.encode("ascii")


def main():
    parser = PrivateParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--sheet", required=True)
    parser.add_argument("--output", required=True)
    args = parser.parse_args()
    try:
        require(os.path.isabs(args.output), "Use an absolute path for the new draft")
        content = convert(private_bytes(args.sheet, 262144))
        # Publish the complete private file without replacing a previous draft.
        with tempfile.NamedTemporaryFile(dir=os.path.dirname(args.output)) as file:
            file.write(content)
            file.flush()
            os.link(file.name, args.output)
    except Mismatch as exc:
        print(exc, file=sys.stderr)
        return 1
    except (ValueError, OSError):
        print("Check the private input, UTF-8 encoding and unused output path", file=sys.stderr)
        return 1
    print("OEM draft prepared for review. No configuration applied.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
