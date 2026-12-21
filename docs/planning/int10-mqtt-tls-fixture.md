# MQTT TLS gateway fixture

The edge agent subscribes to one operator-owned exact topic. A fixture uses only loopback, separate broker reader/writer identities and an ephemeral CA. The existing signed channel lease controls the source kind, reference, protocol, unit and minimum interval. The gateway rejects credential files when TLS is not configured and revalidates the opened file descriptor before reading private credentials or CA material.

The edge CI job runs `tests/edge/roundtrip.py` against a disposable PostgreSQL database, API, local TLS proxy, Rust edge process and isolated Mosquitto broker. Its MQTT section checks invalid credentials and CA, private file and symlink rejection, wildcard and wrong unit mappings, retained replay, wrong topic, successful live observation, minimum interval and fixture provenance after upload.

This is software verification, not commissioning. Measured telemetry requires a site-owned broker, protected local configuration and credentials, an approved channel, an explicit transport CA and independent site acceptance. Do not use the fixture account, certificates, topics or values for production. The dependency audit release gate is separate; protocol fixture success does not establish that the dependency advisory inventory is clean.
