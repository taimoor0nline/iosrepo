"use client";
import { useState, type FormEvent } from "react";
import {
  Eye,
  Pencil,
  ShieldCheck,
  Ban,
  ArrowLeft,
  FileUp,
  CopyPlus,
  Play,
  ClipboardCheck,
} from "lucide-react";
import ValidationCaseLink from "./ValidationCaseLink";
import PilotEvidence from "./PilotEvidence";
import CalibrationEvidence from "./CalibrationEvidence";
import VirtualRehearsal from "./VirtualRehearsal";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import {
  ErrorState,
  Field,
  FormActions,
  IconButton,
  PageHeader,
  RowMenu,
} from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
import { useIdentity } from "./Shell";
import BomReuse from "./BomReuse";
import {
  ResultManifestImport,
  StoredEvidenceAttach,
  StoredEvidenceSummary,
} from "./StoredEvidence";
import { ArtifactDigest, UrdfAttach, UrdfSummary } from "./RobotStructures";

export const engineeringModules = {
  "retrofit-projects": ["project", "Retrofit projects"],
  "component-inventory": ["component", "Component inventory"],
  "retrofit-bom": ["bom", "Retrofit bill of materials"],
  "commissioning-checklists": [
    "checklist",
    "Inspection & commissioning records",
  ],
  "robot-models": ["robot-model", "Robot model references"],
  "firmware-artifacts": ["firmware", "Firmware artifacts"],
  "validation-test-cases": ["test-case", "Validation test cases"],
  "validation-evidence": ["validation", "Validation evidence"],
  "retrofit-handover": ["handover", "Retrofit handover records"],
} as const;
type Module = keyof typeof engineeringModules;
type Row = Audited & {
  code: string;
  name: string;
  reference: string;
  detail: string;
  category: string | null;
  quantity: number | null;
  unit: string | null;
  outcome: string | null;
  evidenceSource: string | null;
  testCaseId: string | null;
  testCaseVersion: string | null;
  testCaseCode: string | null;
  rollbackReference: string | null;
  importedResult: boolean;
  copiedFromId: string | null;
  copyReference: string | null;
  digest: string | null;
  occurredAt: string | null;
  lifecycle: string;
  projectId: string | null;
  projectCode: string | null;
  profileId: string;
  profileRevision: string;
  reviewReference: string | null;
  reviewedBy: string | null;
  reviewedAt: string | null;
};
const independentReviewCategories = [
  "owner-authorization",
  "oem-interface-review",
  "hazard-assessment",
  "isolation-plan",
  "protective-function-review",
  "operator-qualification",
  "site-security-review",
  "mobile-platform-review",
  "hydraulic-isolation-review",
  "field-communications-review",
  "operational-envelope-review",
  "process-interface-review",
  "hazardous-area-review",
  "customer-handover-review",
];
const categories: Record<string, string[]> = {
  project: ["general", "construction", "mining", "manufacturing", "oil-gas"],
  component: [
    "plc",
    "ecu",
    "gateway",
    "sensor",
    "actuator",
    "controller",
    "other",
  ],
  checklist: [
    "inspection",
    "installation",
    "commissioning",
    "risk-review",
    ...independentReviewCategories,
  ],
  "robot-model": ["arm", "mobile", "quadruped", "biped", "other"],
  firmware: [
    "esp32",
    "stm32",
    "arduino",
    "raspberry-pi",
    "jetson",
    "rp2040",
    "rp2350",
    "other",
  ],
  validation: ["sil", "hil", "bench", "site", "inspection"],
  "test-case": ["sil", "hil", "bench", "site", "inspection"],
};
const labels: Record<string, [string, string]> = {
  project: ["Scope / document reference", "Project objective and scope"],
  component: [
    "Part / serial / asset reference",
    "Manufacturer, model and interface",
  ],
  bom: ["Part number / quote reference", "Part specification"],
  checklist: [
    "Checklist / evidence reference",
    "Inspection criteria and findings",
  ],
  "robot-model": [
    "URDF / CAD artifact reference",
    "Model revision and hardware compatibility",
  ],
  firmware: [
    "Build / artifact reference",
    "Firmware version, board and toolchain",
  ],
  "test-case": [
    "Test procedure reference",
    "Expected results / acceptance criteria",
  ],
  validation: [
    "Evidence artifact reference",
    "Test case, equipment identity and findings",
  ],
  handover: [
    "Handover package reference",
    "Customer, scope and outstanding actions",
  ],
};
const blank = {
  code: "",
  name: "",
  reference: "",
  detail: "",
  category: "",
  quantity: "",
  unit: "",
  outcome: "",
  evidenceSource: "",
  digest: "",
  occurredAt: "",
  parent: "",
};
type Form = typeof blank;
export default function Engineering({ module }: { module: Module }) {
  const [kind, title] = engineeringModules[module];
  const root = "engineering/" + kind;
  const me = useIdentity(),
    manage = me.permissions.includes("engineering.manage");
  const [action, setAction] = useState<
    | "create"
    | "edit"
    | "view"
    | "pilot"
    | "review"
    | "retire"
    | "urdf"
    | "reuse"
    | "reuse-checklist"
    | "artifact"
    | "import-result"
    | "rehearsal"
    | "link-case"
    | "calibration"
    | null
  >(null);
  const [row, setRow] = useState<Row | null>(null),
    [form, setForm] = useState<Form>(blank);
  const [review, setReview] = useState(""),
    [busy, setBusy] = useState(false),
    [error, setError] = useState(""),
    [refresh, setRefresh] = useState(0);
  const [notice, setNotice] = useState("");
  const outcome = kind === "checklist" || kind === "validation",
    digest =
      kind === "robot-model" || kind === "firmware" || kind === "validation";
  function open(a: typeof action, r: Row | null = null) {
    setAction(a);
    setNotice("");
    setRow(r);
    setError("");
    setReview("");
    setForm(
      r
        ? {
            code: r.code,
            name: r.name,
            reference: r.reference,
            detail: r.detail,
            category: r.category ?? (kind === "project" ? "general" : ""),
            quantity: r.quantity == null ? "" : String(r.quantity),
            unit: r.unit ?? "",
            outcome: r.outcome ?? "",
            evidenceSource: r.evidenceSource ?? "",
            digest: r.digest ?? "",
            occurredAt: r.occurredAt
              ? new Date(
                  new Date(r.occurredAt).getTime() -
                    new Date(r.occurredAt).getTimezoneOffset() * 60000,
                )
                  .toISOString()
                  .slice(0, 16)
              : "",
            parent: r.projectId ?? r.profileId,
          }
        : { ...blank, category: kind === "project" ? "general" : "" },
    );
  }
  function close() {
    setAction(null);
    setRow(null);
    setError("");
  }
  function saved() {
    close();
    setRefresh((v) => v + 1);
  }
  function patch(key: keyof Form, value: string) {
    setForm((f) => ({ ...f, [key]: value }));
  }
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      const data = {
        code: form.code,
        name: form.name,
        reference: form.reference,
        detail: form.detail,
        category: categories[kind] ? form.category : null,
        quantity: kind === "bom" ? Number(form.quantity) : null,
        unit: kind === "bom" ? form.unit : null,
        outcome: outcome ? form.outcome : null,
        evidenceSource: kind === "validation" ? form.evidenceSource : null,
        digest: digest ? form.digest : null,
        occurredAt: outcome ? new Date(form.occurredAt).toISOString() : null,
      };
      if (action === "create")
        await api(root, "POST", {
          profileId: kind === "project" ? form.parent : null,
          projectId: kind !== "project" ? form.parent : null,
          data,
        });
      else if (action === "edit" && row)
        await api(root + "/" + row.id, "PUT", { version: row.version, data });
      saved();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  const columns: Column<Row>[] = [
    { key: "code", label: "Code", sort: true, cell: (x) => x.code },
    { key: "name", label: "Name", sort: true, cell: (x) => x.name },
    ...(kind === "project"
      ? []
      : [
          {
            key: "projectCode",
            label: "Project",
            sort: true,
            cell: (x: Row) => x.projectCode,
          },
        ]),
    ...(categories[kind]
      ? [
          {
            key: "category",
            label: kind === "project" ? "Industry" : "Category",
            sort: true,
            cell: (x: Row) => x.category,
          },
        ]
      : []),
    ...(kind === "bom"
      ? [
          {
            key: "quantity",
            label: "Quantity",
            sort: true,
            cell: (x: Row) => x.quantity + " " + x.unit,
          },
        ]
      : []),
    ...(kind === "validation"
      ? [
          {
            key: "evidenceSource",
            label: "Reported source",
            sort: true,
            cell: (x: Row) => x.evidenceSource ?? "Unclassified",
          },
          {
            key: "testCaseCode",
            label: "Test case",
            cell: (x: Row) => x.testCaseCode ?? "Unlinked",
          },
        ]
      : []),
    ...(outcome
      ? [
          {
            key: "outcome",
            label: "Reported outcome",
            sort: true,
            cell: (x: Row) => x.outcome,
          },
          {
            key: "occurredAt",
            label: "Evidence date",
            sort: true,
            cell: (x: Row) => (x.occurredAt ? timestamp(x.occurredAt) : "—"),
          },
        ]
      : []),
    { key: "lifecycle", label: "Status", sort: true, cell: (x) => x.lifecycle },
    ...auditColumns<Row>(),
  ];
  if (action === "link-case" && row)
    return (
      <ValidationCaseLink
        row={row}
        close={close}
        saved={() => {
          setNotice("Test case linked; independent evidence review required.");
          saved();
        }}
      />
    );
  if (action === "rehearsal" && row)
    return <VirtualRehearsal project={row} close={close} saved={saved} />;
  if (action === "import-result")
    return <ResultManifestImport close={close} saved={saved} />;
  if (action === "create" || action === "edit")
    return (
      <>
        <PageHeader
          title={
            (action === "create" ? "Create " : "Edit ") + title.toLowerCase()
          }
        />
        <form className="panel p-5 max-w-4xl grid gap-4" onSubmit={submit}>
          {error && <ErrorState error={error} />}
          <fieldset className="grid md:grid-cols-2 gap-4" disabled={busy}>
            {action === "create" && (
              <Lookup
                status={kind === "project" ? "approved" : undefined}
                endpoint={
                  kind === "project"
                    ? "equipment-profiles"
                    : "engineering/project"
                }
                label={
                  kind === "project"
                    ? "Approved equipment profile"
                    : "Retrofit project"
                }
                value={form.parent}
                change={(v) => patch("parent", v)}
              />
            )}
            <Field label="Code">
              <input
                required
                maxLength={64}
                pattern="[A-Za-z0-9_.-]+"
                value={form.code}
                onChange={(e) => patch("code", e.target.value)}
              />
            </Field>
            <Field label="Name">
              <input
                required
                maxLength={200}
                value={form.name}
                onChange={(e) => patch("name", e.target.value)}
              />
            </Field>
            {categories[kind] && (
              <Field label={kind === "project" ? "Industry" : "Category"}>
                <select
                  aria-label={kind === "project" ? "Industry" : "Category"}
                  required
                  value={form.category}
                  onChange={(e) => {
                    patch("category", e.target.value);
                    patch("evidenceSource", "");
                  }}
                >
                  <option value="">Select</option>
                  {categories[kind].map((x) => (
                    <option key={x}>{x}</option>
                  ))}
                </select>
              </Field>
            )}
            <Field label={labels[kind][0]}>
              <input
                required
                maxLength={200}
                value={form.reference}
                onChange={(e) => patch("reference", e.target.value)}
              />
            </Field>
            <Field label={labels[kind][1]}>
              <textarea
                required
                maxLength={500}
                rows={4}
                value={form.detail}
                onChange={(e) => patch("detail", e.target.value)}
              />
            </Field>
            {kind === "bom" && (
              <>
                <Field label="Quantity">
                  <input
                    type="number"
                    required
                    min="0.0001"
                    max="1000000000"
                    step="0.0001"
                    value={form.quantity}
                    onChange={(e) => patch("quantity", e.target.value)}
                  />
                </Field>
                <Field label="Unit">
                  <input
                    required
                    maxLength={32}
                    value={form.unit}
                    onChange={(e) => patch("unit", e.target.value)}
                  />
                </Field>
              </>
            )}
            {outcome && (
              <>
                <Field label="Reported outcome">
                  <select
                    required
                    value={form.outcome}
                    onChange={(e) => {
                      patch("outcome", e.target.value);
                      patch("evidenceSource", "");
                    }}
                  >
                    <option value="">Select</option>
                    {["pass", "fail", "blocked"].map((x) => (
                      <option key={x}>{x}</option>
                    ))}
                  </select>
                </Field>
                <Field label="Evidence date and time">
                  <input
                    required
                    type="datetime-local"
                    value={form.occurredAt}
                    onChange={(e) => patch("occurredAt", e.target.value)}
                  />
                </Field>
              </>
            )}
            {kind === "validation" && (
              <Field label="Reported evidence source">
                <select
                  required
                  value={form.evidenceSource}
                  onChange={(e) => patch("evidenceSource", e.target.value)}
                >
                  <option value="">Select</option>
                  {form.category === "sil" ? (
                    <>
                      <option value="fixture">Software fixture</option>
                      <option value="external-simulation">
                        External simulation
                      </option>
                    </>
                  ) : form.category === "inspection" ? (
                    <option value="external-perception">
                      External inspection / perception
                    </option>
                  ) : (
                    <option value="measured">Measured hardware evidence</option>
                  )}
                  {form.outcome === "blocked" && (
                    <option value="not-executed">Not executed</option>
                  )}
                </select>
              </Field>
            )}
            {digest && (
              <ArtifactDigest change={(value) => patch("digest", value)} />
            )}
            {digest && (
              <Field label="Artifact SHA-256">
                <input
                  required
                  pattern="[0-9A-Fa-f]{64}"
                  minLength={64}
                  maxLength={64}
                  value={form.digest}
                  onChange={(e) => patch("digest", e.target.value)}
                />
              </Field>
            )}
          </fieldset>
          {outcome && (
            <p className="text-sm">
              This records a reported result. It does not execute a test or
              certify physical equipment.
            </p>
          )}
          <FormActions
            close={() => {
              if (window.confirm("Discard unsaved changes?")) close();
            }}
            busy={busy}
            label="Save"
          />
        </form>
      </>
    );
  if (action === "calibration" && row)
    return (
      <CalibrationEvidence
        model={row}
        close={close}
        saved={(outcome) => {
          setNotice(
            "Draft joint calibration " +
              outcome +
              " recorded; see Validation evidence.",
          );
          saved();
        }}
      />
    );
  if ((action === "reuse" || action === "reuse-checklist") && row)
    return (
      <BomReuse
        target={row}
        checklist={action === "reuse-checklist"}
        close={close}
        saved={(count) => {
          setNotice(
            count +
              (action === "reuse-checklist"
                ? " blocked draft requirements created; see Inspection & commissioning records."
                : " draft BOM lines created; review them in Retrofit BOM."),
          );
          saved();
        }}
      />
    );
  if (action === "artifact" && row)
    return (
      <StoredEvidenceAttach kind={kind} row={row} close={close} saved={saved} />
    );
  if (action === "urdf" && row)
    return <UrdfAttach row={row} close={close} saved={saved} />;
  if (action === "pilot" && row && manage && kind === "project")
    return (
      <>
        <PageHeader title={row.name} />
        <div className="panel p-5 max-w-4xl grid gap-4">
          <IconButton label="Back to register" click={close}>
            <ArrowLeft size={18} />
          </IconButton>
          <PilotEvidence key={row.id} id={row.id} manage />
        </div>
      </>
    );
  if (action === "view" && row)
    return (
      <>
        <PageHeader title={row.name} />
        <div className="panel p-5 max-w-4xl grid gap-4">
          <IconButton label="Back to register" click={close}>
            <ArrowLeft size={18} />
          </IconButton>
          <RecordDetails
            record={row}
            fields={[
              ["Code", row.code],
              ["Project", row.projectCode ?? "—"],
              ["Equipment profile", row.profileId],
              ["Approved profile revision", row.profileRevision],
              [labels[kind][0], row.reference],
              [labels[kind][1], row.detail],
              ...(categories[kind]
                ? [["Category", row.category ?? "—"] as [string, string]]
                : []),
              ...(kind === "bom"
                ? [
                    ["Quantity", String(row.quantity) + " " + row.unit] as [
                      string,
                      string,
                    ],
                  ]
                : []),
              ...(kind === "validation"
                ? [
                    [
                      "Reported evidence source",
                      row.evidenceSource ?? "Unclassified",
                    ] as [string, string],
                    ["Test case", row.testCaseCode ?? "Unlinked"] as [
                      string,
                      string,
                    ],
                    ["Bound case version", row.testCaseVersion ?? "—"] as [
                      string,
                      string,
                    ],
                    [
                      "Rollback / disposition reference",
                      row.rollbackReference ?? "—",
                    ] as [string, string],
                  ]
                : []),
              ...(outcome
                ? [
                    ["Reported outcome", row.outcome ?? "—"] as [
                      string,
                      string,
                    ],
                    [
                      "Evidence date",
                      row.occurredAt ? timestamp(row.occurredAt) : "—",
                    ] as [string, string],
                  ]
                : []),
              ...(digest
                ? [["Declared SHA-256", row.digest ?? "—"] as [string, string]]
                : []),
              ...(kind === "bom" || kind === "checklist"
                ? [
                    ["Derived from record", row.copiedFromId ?? "—"] as [
                      string,
                      string,
                    ],
                    [
                      "Compatibility review reference",
                      row.copyReference ?? "—",
                    ] as [string, string],
                  ]
                : []),
              ["Status", row.lifecycle],
              ["Review reference", row.reviewReference ?? "—"],
              ["Reviewed by", row.reviewedBy ?? "—"],
              ["Reviewed at", row.reviewedAt ? timestamp(row.reviewedAt) : "—"],
            ]}
          />
          {(kind === "test-case" ||
            (kind === "validation" && row.testCaseId) ||
            (kind === "checklist" &&
              independentReviewCategories.includes(row.category ?? ""))) &&
            row.lifecycle === "draft" && (
              <p className="text-sm">
                An administrator other than the creator and last editor must
                review this documentation. Review is not machinery
                authorization.
              </p>
            )}
          {kind === "project" && <PilotEvidence key={row.id} id={row.id} />}
          {kind === "robot-model" && <UrdfSummary key={row.id} id={row.id} />}
          {(kind === "validation" || kind === "firmware") && (
            <StoredEvidenceSummary key={row.id} kind={kind} id={row.id} />
          )}
        </div>
      </>
    );
  return (
    <>
      <PageHeader
        title={title}
        create={manage ? () => open("create") : undefined}
        actions={
          manage && kind === "validation" ? (
            <button className="btn" onClick={() => open("import-result")}>
              <FileUp size={16} /> Import result
            </button>
          ) : undefined
        }
      />
      {notice && (
        <p role="status" className="panel p-3 mb-3">
          {notice}
        </p>
      )}
      <DataTable
        endpoint={root}
        columns={columns}
        sort="code"
        statuses={["draft", "reviewed", "retired"]}
        revision={refresh}
        actions={(r) => (
          <>
            <IconButton label={"View " + r.name} click={() => open("view", r)}>
              <Eye size={16} />
            </IconButton>
            {manage &&
              r.lifecycle === "draft" &&
              !r.importedResult &&
              !r.testCaseId && (
                <>
                  <IconButton
                    label={"Edit " + r.name}
                    click={() => open("edit", r)}
                  >
                    <Pencil size={16} />
                  </IconButton>
                </>
              )}
            {manage && r.lifecycle !== "retired" && (
              <RowMenu label={"More actions for " + r.name}>
                {r.lifecycle === "draft" &&
                  !r.importedResult &&
                  (kind === "firmware" ||
                    (kind === "validation" &&
                      r.evidenceSource !== "not-executed")) && (
                    <button
                      type="button"
                      className="btn justify-start"
                      onClick={() => open("artifact", r)}
                    >
                      <FileUp size={16} /> Verify and store evidence
                    </button>
                  )}
                {r.lifecycle === "draft" &&
                  kind === "validation" &&
                  !r.testCaseId && (
                    <button
                      type="button"
                      className="btn justify-start"
                      onClick={() => open("link-case", r)}
                    >
                      <CopyPlus size={16} /> Link reviewed test case
                    </button>
                  )}
                {r.lifecycle === "reviewed" && kind === "robot-model" && (
                  <button
                    type="button"
                    className="btn justify-start"
                    onClick={() => open("calibration", r)}
                  >
                    <FileUp size={16} /> Record joint calibration
                  </button>
                )}
                {r.lifecycle === "draft" && kind === "robot-model" && (
                  <button
                    type="button"
                    className="btn justify-start"
                    onClick={() => open("urdf", r)}
                  >
                    <FileUp size={16} /> Import URDF
                  </button>
                )}
                {kind === "project" && (
                  <button
                    type="button"
                    className="btn justify-start"
                    onClick={() => open("pilot", r)}
                  >
                    <ClipboardCheck size={16} /> Manage pilot
                  </button>
                )}
                {kind === "project" && (
                  <button
                    type="button"
                    className="btn justify-start"
                    onClick={() => open("rehearsal", r)}
                  >
                    <Play size={16} /> Run virtual rehearsal
                  </button>
                )}
                {r.lifecycle === "draft" && kind === "project" && (
                  <button
                    type="button"
                    className="btn justify-start"
                    onClick={() => open("reuse-checklist", r)}
                  >
                    <CopyPlus size={16} /> Reuse checklist requirements
                  </button>
                )}
                {r.lifecycle === "draft" && kind === "project" && (
                  <button
                    type="button"
                    className="btn justify-start"
                    onClick={() => open("reuse", r)}
                  >
                    <CopyPlus size={16} /> Reuse reviewed BOM
                  </button>
                )}
                {r.lifecycle === "draft" &&
                  !(
                    (kind === "test-case" ||
                      (kind === "validation" && !!r.testCaseId) ||
                      (kind === "checklist" &&
                        independentReviewCategories.includes(
                          r.category ?? "",
                        ))) &&
                    (r.createdBy === me.actorId || r.updatedBy === me.actorId)
                  ) && (
                    <button
                      type="button"
                      className="btn justify-start"
                      onClick={() => open("review", r)}
                    >
                      <ShieldCheck size={16} /> Review
                    </button>
                  )}
                <button
                  type="button"
                  className="btn justify-start"
                  onClick={() => open("retire", r)}
                >
                  <Ban size={16} /> Retire
                </button>
              </RowMenu>
            )}
          </>
        )}
      />
      {row && (action === "review" || action === "retire") && (
        <MutationForm
          title={
            action === "review"
              ? "Review engineering record"
              : "Retire engineering record"
          }
          label={action === "review" ? "Review" : "Retire"}
          close={close}
          save={async () => {
            await api(root + "/" + row.id + "/" + action, "POST", {
              version: row.version,
              ...(action === "review" ? { reviewReference: review } : {}),
            });
            saved();
          }}
        >
          <p>
            {action === "review"
              ? "Lock this documentation revision. Review does not verify artifact contents, test execution, or permission to operate machinery."
              : "Retire this record while retaining its review history."}
          </p>
          {action === "review" && (
            <Field label="Review reference">
              <input
                required
                maxLength={120}
                value={review}
                onChange={(e) => setReview(e.target.value)}
              />
            </Field>
          )}
        </MutationForm>
      )}
    </>
  );
}
