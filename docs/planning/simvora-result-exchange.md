# Simvora Studio result exchange

AxonForge can import an explicitly released Studio engineering run as a draft
software-in-the-loop (SIL) validation record. Studio retains the model and
numerical output. Only the authorized release, including its summary, reported
outcome and result digest, crosses the server boundary. This workflow cannot
establish a physical result or operate equipment.

## Enable a deployment

1. Install the Studio provider version that implements the v1 results endpoint
   and apply its release migration as described in Studio’s
   `backend/EXTERNAL-RESULTS.md`. Enable `Organizations:Enabled`,
   `ExternalAdapters:Enabled`, `ExternalAdapters:LaunchEnabled` and
   `ExternalAdapters:ResultsEnabled` in Studio. Keep the
   issuer, audience, HTTPS public origin, workspace, approved integration
   client and package entitlements under deployment control.
2. Link the provider client and external organization to the authorized Studio
   unit. Map the importing AxonForge actor's UUID in lowercase hyphenated form
   to the Studio run owner through Studio's external user administration.
   The operator must belong to the permitted organization hierarchy.
3. Configure the existing [AxonForge catalog mapping](r10-simvora-discovery.md).
   Use the canonical lowercase Studio workspace UUID for `ProviderWorkspaceId`
   and the linked external organization identifier for `ExternalOrganizationId`.
   Supply a short-lived service bearer with `simvora.catalog.read` and
   `simvora.results.read` in the mapped private token file. Retain the launch
   scope if using [one-time launch](int12-int18-software.md). Rotate the file
   atomically. Keep all bearer and signing credentials out of browser code.
4. Set `Simvora__ResultsEnabled=true` on AxonForge, or set `ResultsEnabled`
   in the existing mounted `Simvora` configuration section. Result exchange
   defaults to disabled. A catalog-only or older provider stays usable without
   results. Check `GET /api/v1/integrations/simvora/capabilities` using a
   human workspace session. Both the local opt-in and provider grants must
   be present for `resultExchangeEnabled` to be true.

## Release and import

The Studio owner who executed a successful engineering run must explicitly
release the result. Durable runs require the recorded worker completion time.
Earlier durable runs without that timestamp are ineligible. A completed
calculation does not imply a passing outcome. Through
Studio's authenticated, CSRF-protected `POST /api/simulations/result-releases/`,
provide `provider` (registered client ID), `externalOrganizationId`,
`externalUserId`, `runId`, the assessed `outcome` (`pass`, `fail` or `blocked`)
and a plain-text `summary` of up to 400 characters. The release lasts 24 hours.
Keep the returned release ID and expiry for revocation. Use the **run ID** to import. The owner can
revoke the release with `DELETE /api/simulations/result-releases/{id}`.
Expiry and revocation prevent future retrieval. Existing AxonForge records
remain subject to their own evidence retention rules.

An AxonForge human user needs `registry.read`, `identity.manage` and
`kinematics.use`. In the Simvora catalog choose **Import result**, paste
the released run ID, select a current project and choose **Import draft**.
Service and partner sessions cannot perform this action.

The equivalent `POST /api/v1/integrations/simvora/results/import` accepts
four UUIDs named `runId`, `projectId`, `projectVersion` and `profileRevision`.
Use the version and profile revision of the selected project. The server
derives the actor from the session and rechecks the provider capability.
It sends the mapped Studio workspace, linked organization, actor and run
identifier to `POST /api/integration/v1/provider/results` with schema version
1. The AxonForge project stays local. The API binds the returned release to
the current project and approved profile in one audited transaction.

A successful import returns HTTP 201 with the draft ID and version. The
validation register retains the original JSON bytes, limited to 16 KiB, as
`simulation-result.json`. The local SHA-256 covers those bytes. The release's
`resultSha256` identifies the source output held by Studio. A workspace can
import a run once, even if two requests overlap. Review an existing record
before retrying a request whose outcome is unknown.

| Response | Operator action |
|---|---|
| 403 or 404 | Check account permissions, linked identities, project visibility, provider grant and release expiry. |
| 409 | Check for an existing validation, refresh the project and verify its approved profile. |
| 429 | Respect the returned retry delay. |
| 502 or 503 | Verify provider version, response contract, mapped workspace, token and service availability. |

The existing offline simulation manifest import remains available separately.
The retained Studio release uses the provider's schema. Keep the original
release for review instead of resubmitting it as a manual result manifest.
