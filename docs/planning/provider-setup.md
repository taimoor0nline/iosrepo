# CorePlatform and Simvora setup

Use `deploy/provider_setup.py` on a trusted Linux operator host with Python
3.10 or later. It manages the API's existing integrated Compose configuration.
Standalone installations need no provider configuration.

## Prepare a private mount

1. Select an operator-controlled absolute directory outside the repository.
   Use mode 0700 if managed by the API account, or 0750 with a group reserved
   for the operator and API. Set `AXONFORGE_INTEGRATION_CONFIG_DIR` to this path.
   The [integrated overlay](int01-int05-integration.md) mounts it read-only at
   `/run/axonforge/integrations` in the API container alone.
2. Use a credential manager to place each authorized credential directly in
   this directory with a separate filename, readable only by its owner or
   the dedicated group. Use 0600 or 0640. Do not use links, shared credential
   files or inline secrets. The setup tool examines file metadata only.
3. Prepare an additions file outside the mount. Use the application's JSON
   property names and the approved identifiers. The illustration below uses
   reserved domains and illustrative IDs. Replace them before use. Include
   only the providers and capabilities authorized for the installation.

```json
{
  "Commercial": {
    "Enabled": true,
    "DirectoryEnabled": true,
    "BaseUrl": "https://core.example.invalid",
    "ProductCode": "AXONFORGE",
    "FeatureCode": "axonforge.capture",
    "UsageDeliveryEnabled": true,
    "UsageMetricCode": "axonforge.samples",
    "UsageStartUtc": "2026-12-01T00:00:00Z",
    "Mappings": [{
      "OrganizationId": "11111111-1111-4111-8111-111111111111",
      "WorkspaceId": "22222222-2222-4222-8222-222222222222",
      "TenantId": "33333333-3333-4333-8333-333333333333",
      "KeyFile": "/run/axonforge/integrations/product.key",
      "UsageReadTokenFile": "/run/axonforge/integrations/usage.jwt"
    }]
  },
  "Simvora": {
    "Enabled": true,
    "BaseUrl": "https://studio.example.invalid",
    "LaunchEnabled": true,
    "ResultsEnabled": true,
    "Mappings": [{
      "OrganizationId": "11111111-1111-4111-8111-111111111111",
      "WorkspaceId": "22222222-2222-4222-8222-222222222222",
      "ProviderWorkspaceId": "44444444-4444-4444-8444-444444444444",
      "ExternalOrganizationId": "linked-org",
      "TokenFile": "/run/axonforge/integrations/studio.token"
    }]
  }
}
```

CorePlatform production deployments require the exact uppercase product code
`AXONFORGE`. This is the default when `Commercial.ProductCode` is absent.
Feature and metric names keep their lowercase `axonforge.` prefix.
For a legacy test deployment registered as `axonforge`, explicitly set that
lowercase value in the reviewed mount **before upgrading**. The additions
tool will not change the effective product code of an active mapping.
No request retries under a different product identity.

The commercial mapping uses a CorePlatform tenant UUID and product key.
Each metering event requires the registered metric and approved UTC cutoff.
Scheduling is a separate explicit setting. For [usage reconciliation](coreplatform-usage-reconciliation.md)
supply the distinct tenant-scoped read token file. Omit that field to keep
readback disabled. Billing decisions remain with CorePlatform.

Machine identity is optional and independent of commercial metering.
When used, add a `CorePlatform` section with `Enabled`, `BaseUrl` and
`Mappings`. Each entry needs the local `OrganizationId`, `WorkspaceId` and
the registered `TenantPublicId`. The API still requires a local service
account binding. Browser SSO uses its existing separate PKCE configuration.

Studio catalog access uses the approved provider workspace and token.
Launch and results require the linked external organization and authorized
actor. Results additionally require a canonical lowercase Studio workspace
UUID and a provider that grants the results capability. Imported simulations
remain separate from hardware measurements.

## Preview, apply and verify

```bash
python3 deploy/provider_setup.py preview "$AXONFORGE_INTEGRATION_CONFIG_DIR" /private/additions.json
python3 deploy/provider_setup.py apply "$AXONFORGE_INTEGRATION_CONFIG_DIR" /private/additions.json
python3 deploy/provider_setup.py check "$AXONFORGE_INTEGRATION_CONFIG_DIR"
```

Preview checks the proposed state without writing. Check inspects the current
configuration. Output lists enabled capabilities and mapping counts without
paths, keys or tenant IDs. A nonzero exit blocks the operation.

Apply locks the mount directory, checks for conflicting edits and atomically
publishes `config.json` only if changed. New files use mode 0600. Ensure
the non-root API container account has read access before restarting it.
Repeated identical additions are safe. Add a workspace to an existing provider
by supplying its section with only the new `Mappings` entry. Existing scopes
can opt into readback or results without remapping. Review provider flags
carefully because enabling a feature applies across that provider's mappings.
The additions tool rejects changed destinations, credential paths, tenant
bindings and metering terms. For an existing enabled provider, use the
dedicated rotation transaction below. Handle removals and scope changes
through the approved deployment and backup process. Preserve the pre-change
configuration in private storage.

## Controlled provider credential rotation

Stage a separately issued credential as a new, private single-link file in
the integration directory. Use the same operator-approved ownership and
permissions as the existing API-readable credential. Do not include credential
values in a request, terminal arguments or logs. A rotation request contains
only references and the existing tenant scope, for example:

```json
{
  "rotations": [
    {
      "provider": "Commercial",
      "OrganizationId": "11111111-1111-4111-8111-111111111111",
      "WorkspaceId": "22222222-2222-4222-8222-222222222222",
      "field": "KeyFile",
      "expected": "/run/axonforge/integrations/product-key-current",
      "replacement": "/run/axonforge/integrations/product-key-next"
    }
  ]
}
```

Run `python3 deploy/provider_setup.py rotate-preview DIRECTORY ROTATIONS.json`
then `python3 deploy/provider_setup.py rotate-apply DIRECTORY ROTATIONS.json`.
Supported fields are Commercial `KeyFile`, `UsageReadTokenFile`, and
Simvora `TokenFile`. Up to 100 changes are validated together, using the
existing exact workspace mapping, explicit expected reference and a new
unassigned private filename. The transaction cannot swap credentials between
tenants, change destinations or bind a new tenant. It neither reads secret
contents nor deletes the old files. Reported restart requirements are not
evidence that replicas have reloaded.

Restart every matching API replica under the approved deployment procedure;
run authorized provider checks before disabling the prior credentials at
their source. If recovery is required, explicitly preview a reverse rotation
only if the old credential remains valid and approved. Do not roll back a
compromised or revoked credential. SMTP, Kerberos, edge signing and audit
signing key lifecycle/custody are separate operator-managed processes.

Restart the API to load settings. Run the [authorized staging checks](qa01-qa05-acceptance.md)
and review provider-side permissions separately. Offline setup does not verify
credentials, tenant ownership, actual delivery or invoice settlement, and
does not contact a provider.

## Optional operational controls

The same private, read-only API mount accepts operator-managed
`AuditExport` and `OperationalAlerts` sections. The provider additions tool
preserves these sections; it does not grant or modify operational permissions.
Provision the separate audit signing key under the API account with mode
0400 or 0600, not the edge signing key or a provider token. Do not place PEM
content in JSON. For example:

```json
{
  "AuditExport": {
    "SigningKeyFile": "/run/axonforge/integrations/audit-signing.pem"
  },
  "OperationalAlerts": {
    "Enabled": true,
    "IntervalMinutes": 5,
    "EscalationMinutes": 30
  }
}
```

Merge these settings into the reviewed private configuration along with
the authorized `Email` section (enabled SMTP, protected secret file
references). A workspace administrator must separately opt in to alerts
using their verified email. Restart matching API replicas only after
migration and runtime grants. Verify signing and email delivery before
accepting the installation. The setup check inspects audit key metadata
but does not read the key or test the relay; the audit export verifies the
actual key when used.
