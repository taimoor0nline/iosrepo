# R09 — equipment profile revision and review

Extends the original `equipment_profiles` registry rather than maintaining a
second set of machine profiles. Existing profiles migrate to draft with their
original name, asset and revision unchanged. New profiles require machine name,
manufacturer, model and a document/SOP reference. Scope is always derived from
a verified human session; partner and service credentials do not have access.
Internal registry readers can inspect the register; only internal administrators
with registry access can create, edit drafts, approve and retire profiles.

- Reuse shared grid with bounded server paging, sorting, search, lifecycle and
  creation/modification audit filters. Create uses a dedicated six-field form;
  view, edit, approval and retirement use small modal workflows and row icons.
- Asset and revision number are fixed on creation. A version check prevents
  stale edits. Revisions are unique per asset; the approved revision UUID,
  approval reference, reviewer and timestamp are retained on retirement.
- Database transition trigger rejects changes to approved profile content and
  all changes or deletion after retirement, even outside the API. Approval
  cannot be inferred for existing legacy rows. A new revision is a new draft.
- Multiple historical approved revisions may exist; this register does not
  mark any as the active deployed configuration. A reviewed document reference
  is not a physical-safety certification or command permission, and cannot
  enable actuation. The review is a single authorized administrator action,
  not a multi-party commissioning sign-off.
- Identity audit events are written transactionally using the existing workspace
  lock. Downgrade refuses to discard review evidence or newly populated fields.

Verification uses PostgreSQL-backed API and Chromium tests with virtual machine
metadata only; no physical asset or certification is claimed. Test assertions
cover stale versions, duplicate revision, unauthorized/foreign-scope writes,
viewer read-only access, audit events, database immutability and legacy upgrade.

Pending R09: retrofit project register, BOM/quote-ready scope, controller and
sensor inventory, deeper document management, checklists and multi-step
commissioning sign-off/change/deployment lifecycle, equipment-specific approved
capability gating linked to the revision. No command output is present.
