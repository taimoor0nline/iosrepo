# Offline OEM mapping and signal comparison

## Prepare a draft from a customer sheet

Use the source manual and approved mapping sheet for the specific model and revision.
Keep customer files outside the repository in a private directory on Linux.
Export as UTF-8 CSV with this exact header. In a spreadsheet, format identifiers,
numbers and JSON as text **before entry**. Conversion cannot undo earlier rounding.
The following two rows are synthetic examples.

```csv
kind,key,label,unit,type,value,protocol,sourceRef,settings
parameter,shaft.rating,Speed,rpm,number,9007199254740993.05,,,
signal,fluid.temperature,درجة الحرارة,°C,,,custom.bus,Test sensor,"{""register"":42,""scale"":0.10000000000000000001}"
```

- Each parameter uses `text`, `number`, `boolean` (`true` or `false`) or `json` and an optional unit. Leave the final three columns empty.
- Each signal uses a unit, protocol, source reference and a JSON settings object. Leave type and value empty. Double quotes inside a quoted CSV cell must be doubled.
- For `modbus-tcp`, use the exact five settings and source reference format described below. The converter checks the register span and scale without contacting equipment. For other protocols, review the custom settings against the manufacturer's documentation.
- Exclude credentials, local endpoints, personal information and private notes. The converter rejects common credential keys. Free text still needs review.

Use an operator-owned input file with mode `0600` (up to 256 KiB) and a new path for the output. Run from the repository root.

```sh
python3 -B tools/integration/oem_sheet.py \
  --sheet /private/mappings.csv --output /private/draft.json
```

The converter checks all rows before creating a private output. It rejects duplicate
keys, repeated signal sources within a protocol, malformed JSON and out-of-range
sizes. The output contains only the parameters and signals for a [registry draft](oem-registry.md).
It carries no approval, profile assignment or gateway configuration. Import it
under **Equipment profiles → OEM configuration → Create draft → Import JSON**.
Check the target profile and every value against the source, enter the change
reference and save. A second administrator must review the draft. Only use
the approved export for the comparison below.

## Compare an approved signal

A site operator can compare one approved `modbus-tcp` signal with the existing read-only [native connector map](../../native/src/edge/connectors.rs). The checker does no network I/O, executes no device commands and writes no configuration. Other protocols and custom settings remain available for documentation. The checker rejects them for this comparison.

### Inputs

Keep all three files on the site host, outside source control. Use absolute paths to private regular files owned by the operator (Linux, mode `0600`, no symlinks). Use UTF-8 JSON with unique field names.

1. Download the approved OEM documentation export for the current equipment profile (limit 256 KiB). For the chosen signal, enter the following object in **Settings** before review and approval. The exported `settings` field holds its JSON text.

   ```json
   {
     "unitId": 1,
     "register": 100,
     "registerTable": "input",
     "registerFormat": "u16",
     "scale": 0.1
   }
   ```

   Use a source reference of 1–120 ASCII letters, digits, dots, underscores or hyphens. Use a zero-based register offset, a unit ID from 1 to 247 and a nonzero scale of magnitude at most 10⁹. Tables are `input` or `holding`. Formats are `u16`, `i16`, `u32-be`, `i32-be`, `f32-be`, `u32-word-swap`, `i32-word-swap` or `f32-word-swap`. Two-word formats require an offset of at most 65534. Specify all five fields even when the local map uses the native defaults of `input` and `u16`.

2. Obtain the commissioning policy from the trusted site reviewer (limit 16 KiB). The reviewer must verify the approved profile belongs to the channel asset, review the mapping against the OEM manual and pin the SHA-256 digest of the exact approved export bytes. Transfer the policy independently of the document. Reformatting the export changes the digest. Use a fresh approved `DeviceChannel` record from the intended gateway and its exact approved revision. The policy binds the equipment catalog names to the device's reported identity strings, which may differ.

   Example policy for a disposable loopback fixture, with a placeholder digest and illustrative identifiers

   ```json
   {
     "exportSha256": "<64 lowercase hex digits from site review>",
     "profileId": "11111111-1111-4111-8111-111111111111",
     "profileRevision": "22222222-2222-4222-8222-222222222222",
     "revision": 1,
     "manufacturer": "Example OEM",
     "model": "Pressure 1",
     "approvalReference": "APP-1",
     "assetId": "33333333-3333-4333-8333-333333333333",
     "signalKey": "pressure",
     "endpoint": "127.0.0.1:1502",
     "channel": {
       "id": "44444444-4444-4444-8444-444444444444",
       "assetId": "33333333-3333-4333-8333-333333333333",
       "code": "P1",
       "protocol": "modbus-tcp",
       "sourceRef": "tank.pressure",
       "unit": "kPa",
       "sourceKind": "fixture",
       "minIntervalSeconds": 2,
       "approvedRevision": "55555555-5555-4555-8555-555555555555"
     },
     "identity": {
       "vendor": "Example",
       "productCode": "P1",
       "firmwareRevision": "1.0",
       "manualReference": "M2"
     }
   }
   ```

3. Supply the existing private connector map (limit 64 KiB, at most 16 entries). The selected entry requires an [OEM binding](int12-int18-software.md#int-18-exact-oem-modbus-identity-and-revision-binding) containing the four identity fields, `channelId` and `approvedRevision`. The endpoint stays local. Never upload this map or the policy.

### Run from the repository root

```sh
python3 -B tools/integration/oem_check.py \
  --export /private/oem.json --policy /private/policy.json \
  --connections /private/connections.json --signal pressure
```

Exit 0 means the selected records agree. Any other exit requires review. The checker reports no file contents or endpoint values. It cannot authenticate the reviewer, establish current approval or lease validity, verify other mappings or identify a physical device. Refresh the policy after changes. Native lease checks, runtime device identification, independent engineering approval and supervised commissioning still apply.

With INT-32, the offline checker and native local map use exact
`(protocol, sourceRef)` pairs. A source reference may be reused by a different
transport; duplicates within the same protocol are rejected. The selected
Modbus mapping must still match the approved channel, register settings,
source kind, device identity and endpoint.
