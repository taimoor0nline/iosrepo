# System architecture

## Product boundaries

| Component | Responsibility |
|---|---|
| AxonForge | Asset/site inventory, retrofit engineering and commissioning, local edge gateway/device lifecycle, measured telemetry, operations, equipment-specific approved command adapters, audit and application permissions |
| CorePlatform | Optional per-product SaaS control plane: tenancy, identity/provisioning, packages, entitlements, subscriptions, billing, usage and commercial governance |
| Simvora and oil-gas-simulation | Existing virtual machinery/robots, numerical simulation, training, digital-twin models/evidence review and perception; accessed through versioned interfaces, never duplicated |
| Rust runtime | Authorized local OT/robot connectivity, observations, identity, buffering, quality and approved local equipment-specific supervisory interfaces; independent safety systems retain authority |

CorePlatform's existing README describes a reusable control plane per product deployment, not a shared multi-product runtime. Retain an AxonForge-owned application database and application RBAC. No direct dependency on a CorePlatform database. Establish the exact token, tenant mapping, provisioning and entitlement contracts in R05/R13 against the existing API. Do not assume an OIDC provider exists merely because federation is planned.

## Deployment and trust boundaries

See [SaaS edge and controller integration](saas-edge-and-controller-integration.md) for customer-side installation, supported/proposed controller boundaries and the separate physical commissioning gates.

- Standalone: local identity, organizations, teams, workspaces, application database and local Rust runtime. CorePlatform is optional.
- Integrated: verify identity and tenant mapping against supported CorePlatform API/token mechanisms; use server-to-server scoped credentials and cache entitlements with explicit expiry. Commercial outages cannot bypass local authorization or invalidate safe-stop capability.
- UI uses Next.js App Router and a shared Tailwind CSS 4 component system aligned with CorePlatform's frontend stack. Use a same-origin authenticated application API/BFF design; never expose edge runtime credentials in browser clients.
- Backend uses .NET 10 with Domain, Application, Infrastructure and API boundaries. Domain has no dependency on HTTP, EF or hardware. Application defines interfaces and use cases. Infrastructure implements persistence and adapters. API performs authentication, request validation and response mapping.
- PostgreSQL persists application metadata and audit records. Use explicit migrations and indexed tenant/workspace queries. High-rate telemetry storage and retention are distinct from CRUD audit metadata.
- Runtime communication starts with versioned observations and read-only adapters. The monitoring release has no machine command route. Any later approved command capability uses a separately reviewed local interface; OEM/PLC/ECU and independent protective functions retain authority. No public exposure of the existing unauthenticated prototype endpoints.
- External integrations use documented, versioned contracts with bounded timeouts, failure handling, scoped credentials and idempotency for mutations.

## Repository boundaries

Existing: native/, src/Robotics.Api/, src/Robotics.Domain/, src/Robotics.Application/, src/Robotics.Infrastructure/, tests/Robotics.Tests/.

R02 supplies the scoped PostgreSQL registry, migrations, audit evidence and application/query contracts with explicit dependency direction. Actor/workspace anchors are not an identity provider. R03 supplies [standalone administration](../api/local-identity.md), credential and session management, and authenticated asset reads. Other registry operations remain unmapped. R04 implements the Next.js frontend, same-origin BFF with HTTP-only session cookies, shared administration components and notification outbox. SMTP credentials and encryption keys are deployment secrets; notification transport does not participate in machine safety. R06 introduces a separate read-only Rust edge-agent binary, deployment-pinned signed configuration, purpose-bound expiring enrollment and revocable device credentials. Gateway state files are private to the Unix service account. The application persists credential digests and administrative audit events; it does not give edge credentials a general API or browser session. Later runtime crates will isolate transport, model, numerical algorithms and safety interfaces where the need is demonstrated. Do not scatter empty projects or fake modules.

## Safety and validation

Start with read-only observations. Treat an OT connection as a site-controlled integration, not a generic client device. Any powered operation requires manufacturer documentation/permission, an independently assessed safety design and verified protective functions, suitable qualified operators, documented limits, controlled commissioning and separate evidence. Never treat an HTTP/WAN service, billing, browser, generic edge protocol or perception model as the independent safety/stop authority. See [industrial retrofit scope](../planning/industrial-retrofit-scope.md).

Every release claims only hardware and workflows supported by recorded software, integration and bench evidence. Simulated or fixture data must be identified as such; absence of physical evidence blocks hardware acceptance.

## Identity and administration

R03 covers local login/logout, password recovery, session revocation, user creation/view/edit/activation/deactivation, custom roles and operation-level permissions, profiles and scoped service accounts. R05 implements host-managed organization/workspace provisioning with separate workspace accounts, customer/site/location/team administration and explicit partner site restrictions. Optional CorePlatform machine identity uses live scoped introspection plus a host-approved tenant/workspace mapping and local service binding; no CorePlatform credential is stored. [INT-26 through INT-30](../planning/organization-access.md) add a host-approved directory, directional links between verified local accounts, multiple workspace roles, site and asset restrictions, and invitation and seat checks. Only the target account supplies permissions after a switch. Provider claims cannot create links or grant platform rights. R14 adds system configuration, backup and audit history surfaces. Default role templates: Super Administrator, Organization Administrator, Site Manager, Retrofit Engineer, Robotics Engineer, Maintenance Engineer, Operator, Researcher and Viewer. Site/operator permissions alone do not authorize machine actuation; actual capability approvals are equipment- and revision-specific. Authorization uses permission policies rather than hardcoded role checks in modules.

## Industrial data and operation boundaries

- Site machine, OEM PLC/ECU and approved safety equipment remain separate from the Rust edge agent. Initial gateways observe authorized data only. Legacy instrumentation is integrated through approved measurement/industrial I/O gateways.
- Local edge authenticates/enrolls with scoped identity, enforces approved machine capability/map revision, records timestamp/unit/quality/source, buffers telemetry offline and forwards to the application over an approved channel. Explicitly show stale or disconnected state.
- Application owns tenant/site/workspace, asset configuration, commissioning/change approvals, versioned profiles, telemetry retention, alerts, diagnostic evidence, audit and reports. Separate equipment approval from ordinary CRUD roles; preserve local protection and ownership.
- Use existing digital-twin/analysis/training/perception services as optional data consumers. Provide versioned export/handoff with equipment identity, revision, units, timestamps and evidence provenance. Do not deploy private source or dependency credentials in public repository.
- The later equipment-specific control lane must be separately commissioned and evaluated by qualified engineers. No default write path, generic PLC/ECU command console, Internet actuator interface or safety-controller replacement. Avoid creating a parallel SCADA or general simulator.
