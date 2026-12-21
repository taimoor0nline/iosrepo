# INT-15: site-local ROS 2 scalar relay

The existing Float64 subscriber emits receipt-time, uncertain-quality observations. An optional Linux operator-managed relay publishes those bounded JSON lines to one approved MQTT topic using MQTT 3.1.1, QoS 1 and no retention. It does not subscribe to MQTT, create ROS topics, send device commands, or bypass the existing gateway's channel approval and durable queue. This supplements the existing site-gateway contract, not a replacement for ROS or Simvora.

Install the distribution's `python3-paho-mqtt` package (Paho MQTT Python client; EPL-2.0/EDL-1.0 upstream, preserve distribution notices) in a dedicated ROS 2 environment. The authorized site operator configures the relay service account and broker ACL. The relay accepts only a private, owner-held, non-symlink JSON configuration:

- `sourceKind`: fixture or measured. Fixtures may only use a loopback broker without credentials. Measured sources require `caFile` (private absolute PEM) and `credentialsFile` (private absolute JSON containing username/password).
- `host`: approved broker IP (matching the TLS certificate for measured sources); `port`: broker port.
- `topic`: exact approved topic, no wildcards or system topics; `clientId`: separate publisher client ID (not the gateway subscriber's).
- `unit`: exact mapped unit; `minIntervalSeconds`: approved sampling interval (1–3600).

Use the approved ROS topic and exact unit against the authorized mapping. For a software fixture:

```sh
python3 tools/integration/ros2_observe.py --topic /approved/scalar --unit m/s | \
  python3 tools/integration/mqtt_relay.py --config /private/relay.json
```

The default ROS output includes local `sourceKind` set to `fixture`. Use that
setting for every simulated publisher. For a site-approved physical source,
run the subscriber with `--source-kind measured` and supply a matching relay
configuration. The relay checks local source kind before removing it from the
outgoing MQTT payload. A label cannot authenticate the source. The subscriber
stops after 30 seconds without valid scalar data. Set `--timeout` between 1 and
3600 seconds to suit the approved publication interval. Invalid values cannot
extend the timeout.

Use the platform's existing signed channel and MQTT subscriber mapping. The local pipeline/service account owns source trust; do not accept stdin from a browser or untrusted network. Samples must be fresh, explicit UTC receipt-time and uncertain quality. The relay throttles to the configured interval and stops on malformed/stale input or unavailable broker receipt. It does not claim reliable delivery before the Edge Gateway has received and durably queued a sample. Supervisors must surface relay failures and use the existing approved deployment/credential-rotation procedure.

Unit tests check config, private files, timestamp/quality/unit, duplicate fields and sampling interval. Local ROS and disposable broker CI fixtures test the components independently. Site DDS/SROS2 policy, TLS broker/ACL and actual device interoperability remain acceptance tasks.
