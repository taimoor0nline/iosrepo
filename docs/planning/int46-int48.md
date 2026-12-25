# INT-46–INT-48 deployment and integration follow-up

## Development

- **INT-46**: extend the existing operator-only provider setup tool with
  explicit preview/apply credential reference rotation. The existing
  configuration lock, validation and atomic publication protect the complete
  change. Credentials are never read or shown. Rotation does not rebind a
  provider or tenant, and does not remove/revoke a credential. See
  [provider setup](provider-setup.md) for staged rotation and recovery.
- **INT-47**: fix the reference Caddy device-only allowlist, which omitted
  the managed configuration acknowledgement endpoint. A regression check
  compares the exact route set with the actual API device endpoints and
  preserves the deny-by-default boundary. The existing signed release,
  local durable queue, lease, quarantine and acknowledgement contracts are
  unchanged; there is no physical actuation or new offline storage subsystem.
- **INT-48**: extend the existing release checker to reject missing, writable
  or unexpected runtime mounts, including read-only Docker sockets. The
  approved registry volume and distinct database/migration/runtime secret
  destinations remain explicit. Integrated and Kerberos mounts retain
  their specific read-only service boundaries. No secret contents or host
  mount paths are fetched. Database reference-restriction errors are also
  normalized to a conflict response rather than an internal error, without
  returning database details.

An operator may also check the actual authorized web and dedicated edge TLS
origins alongside the existing local release checks:

```sh
python3 deploy/check_release.py --mode integrated \
  --public-origin https://app.example.invalid \
  --edge-origin https://edge.example.invalid \
  --minimum-certificate-days 30
```

Substitute approved customer-owned origins. The TLS connection verifies the
chain and hostname through the host trust store and does not follow redirects
or send credentials. It checks the login CSP/HSTS and probes the anonymous
edge acknowledgement denial and non-edge route denial; it cannot verify an
authenticated device acknowledgement, certificate renewal or live provider
transaction. The report adds an ingress receipt only when origins were
explicitly supplied. Pass those flags again for each deployment recheck; an
older image receipt does not establish current ingress health.

## Software verification

- 229/229 .NET regression tests passed against disposable UTF-8 PostgreSQL
  17.11. The initial PostgreSQL 19 preview run found reference-restriction
  mapping failures in account/role and asset/location removal. After the
  fix, all three targeted regression tests passed on PostgreSQL 19. This is
  a compatibility check, not certification of the preview database.
- 137/137 Python tests passed, including all four Compose configuration
  tests with the actual standalone Docker Compose v2.39.4 CLI. These
  rendered the standalone, integrated and Kerberos profiles without a
  daemon; no container build, start, scalability or restore was claimed.
- Caddy v2.10.2 validated the updated example. A separate loopback HTTP
  proxy run against the migrated API returned 401 for unauthenticated
  acknowledgement both directly and via Caddy, and 404 for the denied
  non-device route. The Python TLS fixture separately verified certificate
  trust, hostname and lifetime. Neither fixture is a customer TLS endpoint.
- 48/48 web unit tests, TypeScript, ESLint and the standalone production web
  build passed. All 49 existing migrations and runtime permission probes
  passed. No new migration or native/edge implementation was required.
- Independent connected Playwright reruns passed for signed gateway
  release/acknowledgement/rollback, workspace audit export and responsive
  validation-case evidence. The latter now records the actual page URL
  next to every full-page screenshot at all four viewport widths. The
  complete connected-suite result is recorded in the merge review.

## Remaining acceptance and policy decisions

Development is not production acceptance. Physical hardware, bench/HIL
and supervised commissioning, production providers, tenant credentials,
OEM-specific mappings, actual vision models/datasets, Docker host/restore
and sustained load acceptance remain open. Independent security and
licensing review and trusted signing/certificate custody remain necessary.

The organization export remains a bounded catalog, not a full data-portability
or destructive offboarding service. Customer retention, export scope, legal
hold and deletion authorization must be agreed before such functionality can
be safely specified. Centralized cross-replica tracing, metrics collection
and SLO alert routing require a production observability architecture;
the existing workspace health and alert worker remain available. No new
external provider or telemetry dependency is prescribed by this batch.
