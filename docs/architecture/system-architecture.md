# System architecture

## Product boundaries

| Component | Responsibility |
|---|---|
| AxonForge | Robotics inventory, engineering projects, robot models, hardware lifecycle, calibration, commands, local safety, telemetry, user-facing robotics workflows and their application permissions |
| CorePlatform | Optional per-product SaaS control plane: tenancy, identity/provisioning, packages, entitlements, subscriptions, billing, usage and commercial governance |
| Simvora and oil-gas-simulation | External simulation/perception services as applicable; accessed through versioned adapters, never duplicated |
| Rust runtime | Device transport, robot state, units, control, time-critical limits, watchdog and independently supervised stop |

CorePlatform's existing README describes a reusable control plane per product deployment, not a shared multi-product runtime. Retain an AxonForge-owned application database and application RBAC. No direct dependency on a CorePlatform database. Establish the exact token, tenant mapping, provisioning and entitlement contracts in R05/R13 against the existing API. Do not assume an OIDC provider exists merely because federation is planned.

## Deployment and trust boundaries

- Standalone: local identity, organizations, teams, workspaces, application database and local Rust runtime. CorePlatform is optional.
- Integrated: verify identity and tenant mapping against supported CorePlatform API/token mechanisms; use server-to-server scoped credentials and cache entitlements with explicit expiry. Commercial outages cannot bypass local authorization or invalidate safe-stop capability.
- UI uses Next.js App Router and a shared Tailwind CSS 4 component system aligned with CorePlatform's frontend stack. Use a same-origin authenticated application API/BFF design; never expose edge runtime credentials in browser clients.
- Backend uses .NET 10 with Domain, Application, Infrastructure and API boundaries. Domain has no dependency on HTTP, EF or hardware. Application defines interfaces and use cases. Infrastructure implements persistence and adapters. API performs authentication, request validation and response mapping.
- PostgreSQL persists application metadata and audit records. Use explicit migrations and indexed tenant/workspace queries. High-rate telemetry storage and retention are distinct from CRUD audit metadata.
- Runtime communication starts with versioned observation and command contracts; time-critical loops and all stop decisions remain local. No public exposure of the existing unauthenticated prototype endpoints.
- External integrations use documented, versioned contracts with bounded timeouts, failure handling, scoped credentials and idempotency for mutations.

## Planned repository boundaries

Existing: native/, src/Robotics.Api/, tests/Robotics.Tests/.

R02 introduces Robotics.Domain, Robotics.Application and Robotics.Infrastructure with explicit dependency direction; R04 introduces the Next.js frontend and shared components. Later runtime crates will isolate transport, model, numerical algorithms and safety interfaces where the need is demonstrated. Do not scatter empty projects or fake modules.

## Safety and validation

Initially support read-only observations and numerical validation. Powered motion requires independent stop, command leases, range/velocity limits, watchdog, fault recovery, calibrated units, physical isolation and supervised commissioning. Review electrical and mechanical limits for each actual hardware revision. Never route time-critical control or stop authority through HTTP, WAN, billing or perception services.

Every release claims only hardware and workflows supported by recorded software, integration and bench evidence. Simulated or fixture data must be identified as such; absence of physical evidence blocks hardware acceptance.

## Identity and administration

R03 covers local login/logout, password recovery, session revocation, user creation/view/edit/activation/deactivation, custom roles and operation-level permissions, profiles and scoped service accounts. R05 covers organizations, memberships, teams, projects/workspaces and integrated identity provisioning. R14 adds system configuration, backup and audit history surfaces. Default role templates: Super Administrator, Organization Administrator, Robotics Engineer, Operator, Maintenance Engineer, Researcher and Viewer. Authorization uses permission policies rather than hardcoded role checks in modules.
