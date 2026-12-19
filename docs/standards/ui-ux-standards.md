# UI and data grid standards

These are mandatory across all operator, engineering and administration modules. Establish the shared implementation in R04; all later screens consume it.

## Shared layout and styling

- Next.js App Router, React, TypeScript and Tailwind CSS 4 (select and lock a supported stable release during R04, consistent with CorePlatform). One styling framework; no Bootstrap/Tailwind mixture.
- Shared application shell: collapsible sidebar, page header, meaningful breadcrumbs, main content, responsive navigation and common theme tokens. Auth pages use a shared auth layout.
- Shared PageHeader places title left and the primary Create button top-right for authorized users. Do not display non-functional actions.
- Use dense, readable layouts with consistent inputs, type, spacing, buttons, tables, dialogs and feedback. Desktop forms may use aligned two-column fields; narrow layouts stack. No clipping, overlapping, or inaccessible horizontal page scrolling. Wide tables may scroll inside their own container.
- Use one icon library (Lucide React proposed) and centrally defined design tokens. No decorative badges, generated-content labels, redundant instructions or filler. Actual engineering status, errors, accessibility labels and safety information remain visible.
- Responsive support: desktop, tablet and mobile-width admin workflows; keep robot operations explicitly suited to the device and safety requirements. Test at 360, 768, 1024 and 1440 px and with long names and labels.

## DataTable

All record lists use a single typed, reusable DataTable, not independent module table implementations. Business modules supply column definitions, allowed sorts, typed filter options, fetch callbacks and permission-aware actions.

- Search across declared searchable fields; ascending/descending ordering on every applicable sortable data column; clear visual sort state and accessible aria-sort. No sorting on action columns.
- Server-side search, filters, sort and pagination for persistent datasets. Never filter only the current page. Page sizes 10/25/50/100 (default 25); record count and first/previous/next/last controls. Reset to the first page on query/sort/page size changes. Stable secondary sort by record ID.
- Compact filter bar: search, status and relevant module filters; shared date-range controls and Created By/Updated By selectors available for all applicable audited record lists. Advanced filters may expand or use a compact popover without obscuring active filters.
- Created date range and Updated date range are independent from/to calendar date controls. Support clear/reset, open-ended ranges and same-day intervals; validate start <= end. Include the full selected end day in the configured display timezone by sending an exclusive next-day UTC boundary. Include other domain date ranges where relevant. No arbitrary hardcoded date defaults.
- Created By and Updated By use searchable authorized users (stable IDs), not free-text display names. Preserve historical actors, including deactivated accounts. Do not expose cross-tenant user identities.
- Apply/Clear filters, active filter summary, accurate total/filtered result counts and state preservation when returning from record views or edits. Store non-sensitive query state in URL or scoped local UI state.
- Standard audit columns: Created By, Created At, Updated By, Updated At. These must be available in column visibility and visible in detail views. Display configured timezone and actual audit values; no fabricated users or timestamps. Optional columns may be hidden; ensure the primary record identity and actions remain accessible.
- Standard loading/error/empty states, retry, and filtered/no-record distinctions. No fake data in production. Export only if implemented and authorized; use the same filter/scope as list.
- Compact right-aligned action column: eye (View), pencil (Edit), trash (Delete), ellipsis (other permitted actions). Use actual buttons/links, accessible names including record identity, tooltips for icon-only controls, visible keyboard focus, consistent icons and no ambiguous color-only meanings. Hide unauthorized actions and enforce permissions at API. Only display Delete where permitted; confirm destructive changes. No text buttons per row unless the action requires explicit text for safety or clarity.
- Minimum interactive target 24x24 CSS px with spacing and appropriate bigger touch targets; keep icons legible and avoid a row becoming one undifferentiated click target.

## Create, edit and view

| Complexity | Create | Edit | View |
|---|---|---|---|
| Up to five simple inputs with no complex relationships | Shared modal | Same shared modal/form | Read-only modal |
| More inputs, nested/related records, attachments, complex validation or configuration | Dedicated page | Same dedicated form layout | Dedicated read-only details page |

Field count is a default, not a reason to squeeze complicated flows into a modal. Use shared FormSection, FormField, FormActions, RecordDetails and ConfirmDialog. Labels correctly associated with inputs; show required indicators and contextual errors. Align Save/Cancel/Previous/Next on the right; confirm unsaved changes, prevent duplicate submissions and move focus appropriately. Read-only View cannot mutate. Preserve list query on return.

Use modal focus trapping, escape where safe, focus return, semantic headings, keyboard navigation and accessible feedback. Be consistent with WCAG 2.2 AA target.

## Shared frontend component inventory

AppShell, AuthShell, Sidebar, PageHeader, DataTable, TablePagination, FilterPanel, DateRangeFilter, UserFilter, ColumnSelector, RowActions, IconButton, FormField, FormSection, FormActions, RecordDialog, RecordDetails, ConfirmDialog, AuditFields, LoadingState, EmptyState, ErrorState and PermissionGuard. Robotics-only widgets extend the same layout and style tokens.

## Acceptance checks

- Two or more real business modules reuse the same DataTable and shell before R04 is accepted; if R03 APIs are not available, R04 remains partial rather than shipping invented record data.
- Test sort, combined filters across pages, date boundary and timezone behavior, user filter IDs, page count, query restoration, clear/reset, empty and error states.
- Test icon accessibility, role restrictions, create/edit/view modal and page flows, keyboard/focus behavior, validation, duplicate submit prevention and responsive alignment at all target widths.
- Verify that every list displays audit data from backend sources and no unauthorized CRUD operations can be called directly. Tests must cover the API as well as the UI.

## Industrial operations UI

Distinguish measured, imported, simulated, stale, missing and disconnected observations with clear labels, timestamps and units. Show equipment/site identity, verified capability revision, commissioning state and last successful communication. Never show an enabled machine-control button in read-only MMP. Later approved physical operations must use a separate operator workflow with appropriate review, verified capability and authority, not ordinary editable grid actions. A browser or dashboard is not an independent safety system. Alerts identify advisory vs. externally sourced status; acknowledgement records receipt, not correction or protective action. Reuse shared cards, tables, filters and compact layout for industrial inventory and retrofit projects.
