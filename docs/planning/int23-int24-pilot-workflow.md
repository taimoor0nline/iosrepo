# INT-23 and INT-24 pilot documentation

Open a project under Engineering. **View** shows recent activity and blockers.
**Manage pilot** lets authorized users record changes in English or Arabic.
The workflow stores references to customer, support and commissioning records.
Keep personal details, customer secrets and site instructions in the authorized
source system. Recording a deployment has no effect on equipment or services.

## Pilot lifecycle

1. Register a project on the currently approved equipment profile revision.
   Supply customer, support and onboarding references. A reviewed project is
   required to record deployment.
2. Record deployment. Open a support case if needed and record its resolution
   before submitting. These actions record references only.
3. Resolve the listed evidence blockers. Every required industry checklist
   category needs a reviewed pass without drafts or reviewed non-passes.
   Bench, hardware-in-the-loop and site each require reviewed cases with
   passing results for the exact current case versions. An active failed or
   blocked validation prevents submission.
4. Submit for independent documentation review. A different administrator
   may approve the submission. Return incomplete or changed submissions and
   resubmit after correction. Reopen documented projects to record revisions.

The server recomputes the payload digests of active bench, HIL and site results
on submission and approval. These results must be reviewed, marked measured
and bound to current reviewed cases and retained evidence. The server also
compares the submitted asset, site, project and ordered child record versions
at approval. Archiving the asset blocks registration, deployment, submission
and approval. Reactivating it does not restore an earlier submission. A new or changed record invalidates that submission. Ordinary reads
show metadata checks and flag changes since submission or approval. A previous
documentation decision remains in the history even if evidence later changes.

A reported source and matching digest cannot establish the authenticity of
measurements. Qualified engineers must independently assess the site, equipment,
original evidence and protective functions. No action grants control authority
or establishes physical acceptance.

When upgrading from the original pilot workflow, earlier snapshots omit asset
and site versions. Return a pending submission or reopen documented records
and submit them again after reviewing the current evidence. The original
events remain intact. [Site report import](int19-int20-bench-hil.md) accepts
an explicit site ID tied to the project asset.

## API and storage

Both operations use `/api/v1/engineering/project/{id}/pilot-workflow`.
They require a verified human workspace session with `registry.read`. Partner
and service accounts are excluded. The API derives the actor and scope from
the session.

- GET returns the project and workflow versions, current state, references,
  available actions, blockers and 50 most recent events in descending order.
- POST also requires `identity.manage`. Send `projectVersion`, the workflow
  `version` (null for initial registration), `action` and a nonblank `reference`.
  Send `customerReference` and `supportReference` only with `register`. Each
  reference is limited to 120 characters. Read the current state after saving.
  On HTTP 409 refresh and review the evidence before choosing a new action.

Migration `20261221003600_PilotTransitions` adds an append-only history.
A workspace lock serializes changes with engineering writes, and each change
and its audit event commit together. The migration refuses a downgrade that
would discard existing history. Include these records in backup, access and
retention decisions before registering a real pilot.

The automated API and browser scenarios use disposable data. They exercise
review, concurrency, workspace isolation, evidence changes, support and the
handover flow. No real customer or site participated.
