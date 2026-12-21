# QA-01–QA-05 acceptance gates

This is the acceptance plan and evidence-location register for the integrated monitoring product. A source merge, enabled configuration, fixture success or downloaded artifact is not real equipment, provider, security or commercial approval. The default product remains read-only.

| Batch | Disposable candidate verification | Required independent acceptance |
|---|---|---|
| QA-01 | Locked native dependencies, CI RustSec/npm/NuGet audit artifacts, original Cargo notice inventory, Compose workload with 160 synthetic assets across two organizations, 480 alternating scoped requests, header and pagination assertions; full regression | Review and disposition of findings including unsupported dependencies, all package and OS/container notices, infrastructure threat model, pen test, production-like load/storage limits and resilience |
| QA-02 | Existing local PKCE, RFC7662, CorePlatform directory/usage, Simvora catalog and SMTP STARTTLS round-trips; optional scoped HTTPS GET preflight in an authorized staging workspace | Actual CorePlatform product registration/entitlements, tenant mapping, identity provider and token rotation, live usage reconciliation, Studio catalog mapping and test SMTP inbox/verified delivery (no production/customer messages) |
| QA-03 | Locked builds for Windows/Linux, OS discovery without opening interfaces, local fixture queue and lease revocation, three non-flashable embedded CPU builds | Exact remote/controller, operating system, permissions, USB/Bluetooth/serial interface specs, selected embedded board, driver/firmware build and recovery procedure on a qualified bench |
| QA-04 | Read-only protocol fixture, ROS local loopback, independent review and exact-case coverage; simulator provenance rejection for physical HIL | Identified machine and manufacturer-provided approved read-only interface, qualified controls engineer, owner and site authorization, safety review and independent protective functions, bench/HIL physical evidence and disposition |
| QA-05 | Independent evidence review and handover, responsive pilot-report browser screenshots; existing signed package install/tamper/rollback fixture and disposable Compose restore | Approved customer pilot, actual independent commissioning and support/data policies, security/license disposition, OS-trusted signing, authorized production release, reconciliation and rehearsed deployment/rollback |

## Evidence retrieval and interpretation

The candidate's GitHub Actions run publishes the workload report (p50/p95/p99/max and throughput, fixture budget explicitly not an SLA), screenshots at 360/768/1024/1440 px, signed package fixture, CPU builds, Rust advisory scans (JSON and exit codes), npm/NuGet scans and original Cargo notices. A scan error, missing result, vulnerability, unmaintained dependency or license question must remain open until disposition; zero reported vulnerabilities is not certification. The Cargo notice archives are evidence for preparing a distributable notice package, not legal approval. Actual publishing and OS trusted signing are external. Use the exact candidate commit and selected runtime platform when reviewing.

## Live provider staging preflight

Use an existing administrator session to the exact authorized staging workspace (not an API key, provider signing material or customer token). Pass the token over stdin from the private session store, not command arguments. Run only from an approved network:

```sh
python3 tools/qa/provider_preflight.py --origin https://approved-staging.example.invalid \
  --organization <approved-organization-uuid> --workspace <approved-workspace-uuid> \
  --feature axonforge.capture < /private/staging-session-token
```

The command checks the exact organization/workspace before any provider endpoint, commercial entitlement/directory, usage configuration, available catalog page and email configuration. A delivery queue with expired events or tenant/metric conflicts fails preflight even if delivery is enabled. Pending events alone do not indicate failed delivery. The catalog check requires a complete first page with external simulation provenance. It never exposes identities, token, catalog items or recipient, disables redirects/proxies, verifies HTTPS, and only performs GETs. Configuration checks do not send an email, log in through SSO, record usage, or qualify physical integration. Test these with approved disposable accounts and provider reconciliation on a separately authorized staging run. CorePlatform's product API is scoped separately from its human token flow. The Simvora engine is independent; the Studio host owns application/catalog endpoints.

### Check the configured providers in more detail

Add `--reconcile 2026-12-01 2026-12-07` to the staging command to check
a known period with existing receipts. Substitute 1–31 inclusive UTC dates
through today. A pass requires a nonempty set of matched receipts for the
configured metric, identical local, accepted, matched and provider totals,
and zero conflicts, missing, unexpected, expired or pending events. The check
never submits a new event or establishes invoice settlement.

Add `--require-studio` to check that the available catalog advertises both
launch and result exchange. Studio can advertise launch at the host level
even if a specific client lacks launch scope. The check makes no launch
or import request. Exercise a linked test user, a released test run and
the permission denial paths separately before accepting the integration.

## Physical and release gate

Reuse the existing engineering test-case, validation, artifact and pilot evidence registers. Record only actually executed evidence with exact equipment/profile revision and test environment. Retain artifacts, independent reviewer and rollback/disposition. A failed or blocked reviewed result takes precedence over a reported pass; retiring a case retains its history but never qualifies physical equipment. Do not substitute simulated firmware outputs or fixture reports for measured HIL/bench/site results. Do not connect to equipment or open controllers without approved site and hardware plans.

When the user provides authorized staging access, selected physical devices and a supervised pilot, run the corresponding acceptance cases; if not available, record the gate as blocked/external rather than complete.
