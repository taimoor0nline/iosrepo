# R09 — asset management foundation

The asset register now supports creation, view, update and archive through the
existing shared grid and small-record dialog. A site must already exist in
the verified workspace. Code and site remain fixed once created; name and
registration status are versioned. Archive changes status to inactive without
deleting the record or associated channels, observations, or evidence.
Registration status is metadata only, not connectivity or control permission.

Writes require an internal human session with identity.manage and registry.read.
The existing live administrator/workspace lock serializes the mutation with
identity changes. Both registry and identity audit events are committed with
the actual record change. No caller-supplied actor or tenant fields are used.

API and BFF tests were first RED against the absent mutation routes. The
initial backend acceptance scenario passed on a disposable PostgreSQL database;
frontend unit tests passed 7/7, TypeScript, lint and the production build.
Expanded authorization tests and connected Chromium workflow are tracked
separately. This is not full R09 acceptance: project scope, machine/model and
equipment inventory extensions, approved revision and document references,
BOM, engineering checklists and commissioning/change history are still open.

## Final local verification

The expanded API scenario passed, including viewer write denial, cross-workspace
write and archive denial, duplicate code and stale-version rejection, preserved
approval mappings and three registry audit events. Final full backend regression:
76/76 PostgreSQL-backed tests. The production web build passed, with TypeScript,
ESLint and 7/7 frontend unit tests. The final full Chromium regression passed
6/6, including real asset create/edit/archive and channel creation/approval/
retirement using the connected API. The browser tests were adjusted to wait for
the destination heading and scope gateway lifecycle assertions to the intended
row, rather than an ambiguous lifecycle cell. The SMTP STARTTLS fixture delivered
both a test and a recovery message, committed delivery status, and verified the
single-use token. These are software-fixture results, not physical or field
acceptance. Rust compilation and GitHub CI are still pending.

The [equipment profile review iteration](r09-equipment-profiles.md) extends this foundation; see it for the current approved-revision and document-reference scope.
