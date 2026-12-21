import csv
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from oem_sheet import convert


HEADER = "kind,key,label,unit,type,value,protocol,sourceRef,settings".split(",")
PARAM = dict(kind="parameter", key="capacity", label="Capacity", type="number", value="9007199254740993.050")
SIGNAL = dict(kind="signal", key="temp", label="درجة الحرارة", unit="°C", protocol="custom.bus",
              sourceRef="Sensor, A", settings='{"register":42,"scale":0.10000000000000000001}')


def sheet(*rows):
    stream = io.StringIO(newline="")
    writer = csv.DictWriter(stream, fieldnames=HEADER)
    writer.writeheader()
    writer.writerows(rows)
    return stream.getvalue().encode("utf-8-sig")


class OemSheetTests(unittest.TestCase):
    def test_import_document_retains_typed_text_without_scope_or_approval(self):
        rows = [PARAM, dict(PARAM, key="code", type="text", value="00102"),
                dict(PARAM, key="active", type="boolean", value="false"),
                dict(PARAM, key="bands", type="json", value='{"sets":[1,2.00]}')]
        draft = json.loads(convert(sheet(*rows, SIGNAL)))
        self.assertEqual(set(draft), {"parameters", "signals"})
        self.assertEqual(draft["parameters"], [dict(key=p["key"], label=p["label"], unit=None,
                                                   type=p["type"], value=p["value"]) for p in rows])
        self.assertEqual(draft["signals"], [{k: v for k, v in SIGNAL.items() if k != "kind"}])

    def test_rejects_wrong_columns_bad_utf8_and_empty_sheets(self):
        raw = sheet(PARAM)
        for value in (b"", sheet(), raw + b"\xff", raw.replace(b"kind,", b"key,"),
                      raw.replace(b"kind,", b"approval,"), raw.replace(b",,,\r", b",,\r"),
                      raw.replace(b",,,\r", b",,,,\r"), raw + b'"missing end'):
            with self.subTest(value=value), self.assertRaises(ValueError):
                convert(value)

    def test_no_hidden_fields_or_ambiguous_sources(self):
        for row in (dict(PARAM, key="TEMP"), dict(PARAM, kind="approval"),
                    dict(PARAM, key="Access.Token"), dict(PARAM, protocol="custom.bus"),
                    dict(SIGNAL, key="other", protocol="CUSTOM.BUS"),
                    dict(PARAM, label="x\ty"), dict(PARAM, label="🚦" * 61)):
            with self.subTest(row=row), self.assertRaises(ValueError):
                convert(sheet(SIGNAL, row))
        for edit in (dict(unit=""), dict(value="extra"), dict(sourceRef=" leading space"),
                     dict(protocol="bad protocol"), dict(settings="[]"), dict(settings='{"a":1,"a":2}'),
                     dict(settings='{"a":[{"private-key":"never-print"}]}'),
                     dict(settings=r'{"\ud800":1}'), dict(settings=r'{"a":"\ud800"}')):
            with self.subTest(edit=edit), self.assertRaises(ValueError):
                convert(sheet(dict(SIGNAL, **edit)))

    def test_typed_values_depth_and_transport_limits(self):
        for kind, val in (("boolean", "True"), ("number", "01"), ("number", "true"), ("number", "NaN"),
                          ("text", "\0"), ("text", "a"*4097), ("date", "2026"),
                          ("json", "["*9+"0"+"]"*9), ("json", '{"Api_Key":1}')):
            with self.subTest(kind=kind, val=val[:10]), self.assertRaises(ValueError):
                convert(sheet(dict(PARAM, type=kind, value=val)))
        for count, value in ((129, "v"), (16, "v"*4096), (4, "م"*4096), (3, "+"*4096)):
            with self.subTest(count=count), self.assertRaises(ValueError):
                convert(sheet(*(dict(PARAM, key=f"k{i}", type="text", value=value) for i in range(count))))
        full = sheet(*(dict(PARAM, key=f"k{i}") for i in range(128)))
        self.assertEqual(len(json.loads(convert(full))["parameters"]), 128)

    def test_modbus_reuses_local_checker_without_guessing_offsets(self):
        settings = dict(unitId=1, register=65534, registerFormat="i32-be", registerTable="input", scale=0.1)
        row = dict(SIGNAL, protocol="modbus-tcp", sourceRef="tank.pressure", settings=json.dumps(settings))
        self.assertEqual(json.loads(convert(sheet(row)))["signals"][0]["settings"], row["settings"])
        for edit in (dict(sourceRef="invalid space"), dict(settings="{}"),
                     dict(settings=json.dumps(dict(settings, register=65535))),
                     dict(settings=json.dumps(dict(settings, scale=0)))):
            with self.subTest(edit=edit), self.assertRaises(ValueError):
                convert(sheet(dict(row, **edit)))

    def test_command_private_read_no_overwrite_and_redacted_errors(self):
        with tempfile.TemporaryDirectory() as tmp:
            source, output = Path(tmp) / "input.csv", Path(tmp) / "draft.json"
            tool = Path(__file__).with_name("oem_sheet.py")

            def run():
                result = subprocess.run([sys.executable, "-B", tool, "--sheet", source, "--output", output],
                                        capture_output=True, text=True, timeout=5)
                for detail in (tmp, "never-print", "Traceback", SIGNAL["sourceRef"]):
                    self.assertNotIn(detail, result.stderr + result.stdout)
                return result

            source.write_bytes(sheet(PARAM))
            source.chmod(0o644)
            self.assertNotEqual(run().returncode, 0)
            source.chmod(0o600)
            source.write_bytes(sheet(PARAM, dict(SIGNAL, settings='{"token":"never-print"}')))
            self.assertIn("3", run().stderr)
            self.assertFalse(output.exists())
            source.write_bytes(sheet(SIGNAL))
            output.symlink_to(source)
            self.assertNotEqual(run().returncode, 0)
            self.assertEqual(source.read_bytes(), sheet(SIGNAL))
            output.unlink()
            self.assertEqual(run().returncode, 0)
            self.assertEqual(output.stat().st_mode & 0o777, 0o600)
            source.write_bytes(sheet(PARAM))
            self.assertNotEqual(run().returncode, 0)
            self.assertEqual(output.read_bytes(), convert(sheet(SIGNAL)))
