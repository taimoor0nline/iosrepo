# Repository development rules

Read [the roadmap](docs/ROADMAP.md), [architecture](docs/architecture/system-architecture.md), [UI standards](docs/standards/ui-ux-standards.md) and [API standards](docs/standards/api-standards.md) before changing a feature.

- Use dedicated batch branches and concise commits. Record test evidence and blockers; never mark an untested capability complete.
- Keep Rust edge/approved equipment integration local; application business logic belongs in .NET application/domain layers, not the frontend or drivers. Reuse authorized existing simulation, input and analysis contracts; never copy private source into the public repository.
- Use SOLID, dependency inversion, focused components and test-driven development. No god classes, fake services, placeholder actions, duplicate frameworks or dead code.
- Use the shared Tailwind layout, data grid, date-range/user filters, audited records, icon row actions, form and dialog components across all business modules. Do not build a separate UI pattern per feature.
- Authenticate and authorize every protected API operation; enforce tenant and workspace boundaries server-side. Obtain audit principals from verified identity, not client input.
- No unnecessary decorative labels, generated-content attribution, filler copy or comments that restate the code. Explain non-obvious protocol, numerical and safety decisions when needed.
- Verify responsive alignment, accessibility, validation and real interactions before closing UI work.
- Monitoring MMP is read-only. Never enable physical actuation without the equipment-specific OEM/owner authorization, applicable engineering review, verified independent protective functions and supervised site commissioning required by the industrial retrofit scope. Do not infer hardware readiness from software tests.
- Preserve upstream notices and record license provenance before incorporating third-party code, firmware, CAD, models or datasets.
- Run relevant tests and checks; document tools or equipment that prevent verification. Do not merge failing or unverified implementation as accepted.
