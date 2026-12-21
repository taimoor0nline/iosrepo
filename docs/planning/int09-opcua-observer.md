# INT-09: optional site-local OPC UA read-only observer

The local observer uses a selected OPC UA client library to collect one explicitly mapped scalar Value attribute. It includes the configured `sourceKind` in each local JSON line and uses the site-local MQTT relay and the Rust gateway's approved `opc-ua` channel (including its `gatewayReference`). No new browser/API connection path, scan, browse, writes, method calls or machinery command is added. The library handles normal session and namespace metadata; it is not a bundled Rust OPC UA stack.

Install the optional dependency in an isolated Python 3.12 environment with `python -m pip install -r tools/integration/requirements-opcua.txt`. The selected upstream asyncua 2.2.0 library is LGPL-3.0-or-later ([package metadata](https://pypi.org/project/asyncua/2.2.0/)); retain upstream notices, review the complete exact deployed dependency/license/advisory inventory and comply with distribution obligations. No third-party code is vendored or included in desktop packages.

The operator-owned config is an absolute private JSON file owned by the service account (no symlink), with:

- `sourceKind`: fixture or measured. Fixtures are restricted to a numeric loopback IP. Measured sources require the secure configuration below.
- `endpoint`: approved `opc.tcp://` numeric IP, explicit port and optional server path; credentials, discovery URLs, DNS, query and fragment are not accepted.
- `namespaceUri`: documented custom namespace URI; resolve it from the server namespace array each session. `identifier`: exact integer or string NodeId identifier. No wildcard, browse or automatic equipment selection.
- `unit`: exact approved channel unit; `minIntervalSeconds` and `maxSourceAgeSeconds`: integers 1–3600. The unit is an independently approved mapping, not a guessed OPC UA unit.
- `security`: required for measured and permitted for loopback secure fixtures. Provide `serverCertificateFile`, `clientCertificateFile`, `clientKeyFile`, `credentialsFile` and `serverApplicationUri`, `clientApplicationUri`. Files are private absolute paths; certificates and unencrypted private key use DER (key PKCS#8), credentials JSON contains a scoped read-only username/password. Provision client trust/permission on the actual server independently.

The secure client requires Basic256Sha256 SignAndEncrypt, an exact pinned server certificate, expected server application URI and IP SAN, and valid certificate dates. It never establishes trust from discovery or downgrades to an insecure endpoint. The operator must revalidate and rotate pins/credentials upon approved certificate changes and revoke access through the site trust policy. Actual server application authorization, certificate lifecycle and network isolation remain site-owned acceptance gates. Never use an administrator account.

Read one sample with `python tools/integration/opcua_observe.py --config /private/source.json`. To report via the existing gateway, supervise the following local pipeline with pipe-failure propagation, matching explicit provenance, unit, approved revision and exact MQTT topic at both ends:

```sh
set -o pipefail
python tools/integration/opcua_observe.py --config /private/source.json --continuous | \
  python tools/integration/mqtt_relay.py --config /private/relay.json
```

Only good-status numerical scalars with finite, representable values are accepted. Measured nodes must supply a UTC source timestamp within the configured age limit and at most one second ahead of receipt. Only software fixtures may omit the timestamp. Continuous sampling skips a repeated timestamp and stops on a backwards, stale or invalid one. The observer records receipt UTC and uncertain quality. A stale or disconnected source requires operator review.

Install matching observer and relay versions together. The relay checks the local `sourceKind` against its own configuration. It accepts legacy untagged input only for fixture configurations. It rate-limits by both observation time and monotonic time, then strips the local tag before publishing the existing four-field MQTT envelope. A source label records operator intent. The trusted local pipeline, topic ACL and site equipment mapping remain necessary. The gateway enforces channel revision, provenance, sampling interval and durable queue limits.

CI runs an isolated loopback OPC UA fixture including an anonymous software-only endpoint and a separate encrypted, pinned, password-protected session, exact namespace lookup, wrong pin/URI/password and disconnected-source rejection. Unit tests cover configuration, timestamp/status and numeric shape. The MQTT loopback regression remains separate. No physical PLC/server compatibility, site release, or independent security/license approval is established by those fixtures.
