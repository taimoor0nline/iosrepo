# Offline OEM signal comparison

A site operator can compare one approved `modbus-tcp` signal with the existing read-only [native connector map](../../native/src/edge/connectors.rs). The checker does no network I/O, executes no device commands and writes no configuration. Other protocols and custom settings remain available for documentation. The checker rejects them for this comparison.

## Inputs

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

   Use a zero-based register offset, a unit ID from 1 to 247 and a nonzero scale of magnitude at most 10⁹. Tables are `input` or `holding`. Formats are `u16`, `i16`, `u32-be`, `i32-be`, `f32-be`, `u32-word-swap`, `i32-word-swap` or `f32-word-swap`. Two-word formats require an offset of at most 65534. Specify all five fields even when the local map uses the native defaults of `input` and `u16`.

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

## Run from the repository root

```sh
python3 -B tools/integration/oem_check.py \
  --export /private/oem.json --policy /private/policy.json \
  --connections /private/connections.json --signal pressure
```

Exit 0 means the selected records agree. Any other exit requires review. The checker reports no file contents or endpoint values. It cannot authenticate the reviewer, establish current approval or lease validity, verify other mappings or identify a physical device. Refresh the policy after changes. Native lease checks, runtime device identification, independent engineering approval and supervised commissioning still apply.
