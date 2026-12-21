# R10 first iteration — optional external simulation discovery

Scope: independently implemented consumer of a versioned, read-only Simvora catalog.
This does not embed Simvora or duplicate its physics/simulation/training engines.
Only a catalog reference is displayed: it is not a recorded measurement, a
commissioning result, a control authorization or a runnable study.

## Configuration

Disabled by default. For a deployment with approved provider access, the operator
configures the following settings outside source control:

- `Simvora__Enabled=true`
- `Simvora__BaseUrl`: approved HTTPS provider origin, without path/query/credentials.
- `Simvora__Mappings__0__OrganizationId` and `Simvora__Mappings__0__WorkspaceId`:
  existing local organization/workspace UUIDs.
- `Simvora__Mappings__0__ProviderWorkspaceId`: the corresponding opaque provider workspace ID.
- `Simvora__Mappings__0__TokenFile`: absolute path to an operator-managed, read-restricted
  mounted file containing a short-lived service bearer with catalog-read access.
  Provision and refresh the token externally; replace the file atomically before
  expiry. Never put tokens in environment logs, the browser or source control.

Local HTTP fixtures require development mode plus the explicit
`Simvora__AllowLoopbackFixture=true` setting. No redirects or cookies are allowed;
provider timeouts, missing credentials, rejected credentials and malformed
envelopes are fail-closed. A provider error does not invalidate the local session.
The user cannot select an upstream origin, workspace or credential. Catalog
availability and entitlements are enforced at the upstream boundary; the
consumer additionally validates the provider's response workspace and version. Direct catalog requests recheck the capability using the same mounted bearer for both capability and catalog calls; entitlement denial does not fetch catalog data. The file is reread on the next local request to permit atomic token rotation.
A response is limited to 256 KiB; catalog pages are 10, 25 or 50, page numbers
1–10000, search at most 100 characters. No unsupported filtering or sorting
controls are advertised. Catalog ordering is supplied by the provider.

## Acceptance evidence and remaining work

The local authenticated PostgreSQL/API integration tests use an independent
loopback HTTP fixture, including disabled/unmapped states, separate session and
provider credentials, wrong workspace/version, invalid query boundaries,
redirect rejection, upstream auth failures, direct catalog denial and mounted token rotation. Browser navigation has a
standalone fixture test. Live provider OIDC enrollment and token renewal,
entitlements and an enabled browser journey against the actual provider remain
separate acceptance items.

Pending: approved launch workflow (if required), scenario/replay or training
references, result exchange and digital twin capture contracts, explicit
measurement provenance review, and live cross-product operational testing.
The current provider catalog interface does not establish a results exchange
contract. No physical command output is added.

The [browser controller rehearsal iteration](r10-controller-training.md) records local training inputs only. It is not a provider launch, exchange or results endpoint.
