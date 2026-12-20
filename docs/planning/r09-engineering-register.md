# R09/R21–R24 engineering record foundations

The shared asset profile registry is extended with revision-linked projects and distinguishable, scoped records for components, BOM quantities, inspection/commissioning checklists, robot model references, firmware artifacts, validation evidence and handover. Each record has an independent draft/review/retire lifecycle, optimistic version, audit actor stamps and a recorded review reference. A project requires an approved equipment profile; dependent records inherit its exact approved revision. Retired profiles/projects cannot receive new or reviewed records. Reviewed content is immutable, including at the database layer. Archive preserves review evidence.

The server validates kind-specific fields: positive fractional BOM quantities, allowed category, explicit reported test outcome and evidence date, and hex SHA-256 references where relevant. These are **declared evidence records**, not file uploads, verified hashes, URDF parsing, firmware flashing, actual test executions, or authorization to operate a machine. HIL/bench/site results are never produced by software simulation. Model import and toolchain integration, template reuse, artifact verification and selected physical equipment remain separate.

UI registers reuse DataTable, audit columns and shared form/detail components. Role/tenant checks follow existing equipment profile authorization; service and partner identities cannot access the register. Complex edit and create forms and record detail views use dedicated full-page layouts; review and retirement use compact shared dialogs.

Software regression, PostgreSQL validation and browser/accessibility acceptance remain for the final validation phase. Existing CI remains enabled.
