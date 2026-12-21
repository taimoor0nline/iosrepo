"use client";
import { useState, type FormEvent } from "react";
import {
  Eye,
  Pencil,
  ShieldCheck,
  Ban,
  CopyPlus,
  SlidersHorizontal,
} from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import {
  ErrorState,
  Field,
  FormActions,
  IconButton,
  Modal,
  PageHeader,
} from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
import OemConfiguration from "./OemConfiguration";
import { useIdentity } from "./Shell";

type Profile = Audited & {
  assetId: string;
  assetCode: string;
  revision: number;
  name: string;
  manufacturer: string | null;
  model: string | null;
  documentReference: string | null;
  lifecycle: string;
  approvalReference: string | null;
  approvedRevision: string | null;
  approvedAt: string | null;
  approvedBy: string | null;
  copiedFromId: string | null;
  compatibilityReference: string | null;
};
const root = "equipment-profiles";
const initial = {
  assetId: "",
  revision: 1,
  name: "",
  manufacturer: "",
  model: "",
  documentReference: "",
};
const columns: Column<Profile>[] = [
  {
    key: "assetCode",
    label: "Asset code",
    sort: true,
    cell: (x) => x.assetCode,
  },
  { key: "revision", label: "Revision", sort: true, cell: (x) => x.revision },
  { key: "name", label: "Name", sort: true, cell: (x) => x.name },
  {
    key: "manufacturer",
    label: "Manufacturer",
    sort: true,
    cell: (x) => x.manufacturer ?? "—",
  },
  { key: "model", label: "Model", sort: true, cell: (x) => x.model ?? "—" },
  {
    key: "lifecycle",
    label: "Lifecycle",
    sort: true,
    cell: (x) => x.lifecycle,
  },
  ...auditColumns<Profile>(),
];
export default function EquipmentProfiles() {
  const me = useIdentity();
  const manage = me.permissions.includes("engineering.manage");
  const [action, setAction] = useState<
    "create" | "view" | "edit" | "approve" | "retire" | "reuse" | "oem" | null
  >(null);
  const [row, setRow] = useState<Profile | null>(null);
  const [form, setForm] = useState(initial);
  const [approval, setApproval] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  function open(a: typeof action, x: Profile | null = null) {
    setRow(x);
    setAction(a);
    setApproval("");
    setError("");
    setForm(
      x
        ? {
            assetId: x.assetId,
            revision: x.revision,
            name: x.name,
            manufacturer: x.manufacturer ?? "",
            model: x.model ?? "",
            documentReference: x.documentReference ?? "",
          }
        : initial,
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
  async function save() {
    if (action === "create") await api(root, "POST", form);
    else if (row && action === "reuse")
      await api(root + "/" + row.id + "/reuse", "POST", {
        version: row.version,
        assetId: form.assetId,
        revision: form.revision,
        compatibilityReference: approval,
      });
    else if (row && action === "edit")
      await api(root + "/" + row.id, "PUT", {
        version: row.version,
        name: form.name,
        manufacturer: form.manufacturer,
        model: form.model,
        documentReference: form.documentReference,
      });
    else if (row && (action === "approve" || action === "retire"))
      await api(root + "/" + row.id + "/" + action, "POST", {
        version: row.version,
        ...(action === "approve" ? { approvalReference: approval } : {}),
      });
    saved();
  }
  async function create(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await save();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  const fields = (
    Object.entries({
      name: "Name",
      manufacturer: "Manufacturer",
      model: "Model",
      documentReference: "Document / SOP reference",
    }) as ["name" | "manufacturer" | "model" | "documentReference", string][]
  ).map(([key, label]) => (
    <Field key={key} label={label}>
      <input
        required
        maxLength={key === "name" || key === "documentReference" ? 200 : 120}
        value={form[key]}
        onChange={(e) => setForm((f) => ({ ...f, [key]: e.target.value }))}
      />
    </Field>
  ));
  if (action === "oem" && row)
    return <OemConfiguration profile={row} manage={manage} close={close} />;
  if (action === "create")
    return (
      <>
        <PageHeader title="Create equipment profile" />
        <form className="panel p-5 max-w-4xl grid gap-4" onSubmit={create}>
          {error && <ErrorState error={error} />}
          <fieldset disabled={busy} className="grid md:grid-cols-2 gap-4">
            <Lookup
              endpoint="assets"
              label="Asset"
              value={form.assetId}
              change={(v) => setForm((f) => ({ ...f, assetId: v }))}
            />
            <Field label="Revision">
              <input
                type="number"
                required
                min={1}
                max={2147483647}
                value={form.revision}
                onChange={(e) =>
                  setForm((f) => ({ ...f, revision: Number(e.target.value) }))
                }
              />
            </Field>
            {fields}
          </fieldset>
          <FormActions
            close={() => {
              if (window.confirm("Discard this draft?")) close();
            }}
            busy={busy}
            label="Save"
          />
        </form>
      </>
    );
  return (
    <>
      <PageHeader
        title="Equipment profiles"
        create={manage ? () => open("create") : undefined}
      />
      <DataTable
        endpoint={root}
        columns={columns}
        sort="name"
        statuses={["draft", "approved", "retired"]}
        revision={refresh}
        actions={(x) => (
          <>
            <IconButton label={"View " + x.name} click={() => open("view", x)}>
              <Eye size={16} />
            </IconButton>
            {manage && x.lifecycle === "draft" && (
              <>
                <IconButton
                  label={"Edit " + x.name}
                  click={() => open("edit", x)}
                >
                  <Pencil size={16} />
                </IconButton>
                <IconButton
                  label={"Approve " + x.name}
                  click={() => open("approve", x)}
                >
                  <ShieldCheck size={16} />
                </IconButton>
              </>
            )}
            {x.lifecycle !== "draft" && (
              <IconButton
                label={"OEM configuration for " + x.name}
                click={() => open("oem", x)}
              >
                <SlidersHorizontal size={16} />
              </IconButton>
            )}
            {manage && x.lifecycle === "approved" && (
              <IconButton
                label={"Reuse profile " + x.name}
                click={() => open("reuse", x)}
              >
                <CopyPlus size={16} />
              </IconButton>
            )}
            {manage && x.lifecycle !== "retired" && (
              <IconButton
                label={"Retire " + x.name}
                click={() => open("retire", x)}
              >
                <Ban size={16} />
              </IconButton>
            )}
          </>
        )}
      />
      {action === "view" && row && (
        <Modal title={row.name} close={close}>
          <RecordDetails
            record={row}
            fields={[
              ["Asset", row.assetCode],
              ["Revision", String(row.revision)],
              ["Manufacturer", row.manufacturer ?? "—"],
              ["Model", row.model ?? "—"],
              ["Document / SOP reference", row.documentReference ?? "—"],
              ["Lifecycle", row.lifecycle],
              ["Derived from profile", row.copiedFromId ?? "—"],
              ["Compatibility review", row.compatibilityReference ?? "—"],
              ["Approval reference", row.approvalReference ?? "—"],
              ["Approved revision", row.approvedRevision ?? "—"],
              ["Approved by", row.approvedBy ?? "—"],
              ["Approved at", row.approvedAt ? timestamp(row.approvedAt) : "—"],
            ]}
          />
        </Modal>
      )}
      {action === "reuse" && row && (
        <MutationForm
          title="Reuse approved profile as draft"
          close={close}
          save={save}
          label="Create draft"
        >
          <p>
            {row.manufacturer} / {row.model}. Confirm the target machine
            compatibility; no approval is copied.
          </p>
          <Lookup
            endpoint="assets"
            label="Target asset"
            value={form.assetId}
            change={(v) => setForm((f) => ({ ...f, assetId: v }))}
          />
          <Field label="New revision">
            <input
              type="number"
              min={1}
              max={2147483647}
              required
              value={form.revision}
              onChange={(e) =>
                setForm((f) => ({ ...f, revision: Number(e.target.value) }))
              }
            />
          </Field>
          <Field label="Compatibility review reference">
            <input
              required
              maxLength={120}
              value={approval}
              onChange={(e) => setApproval(e.target.value)}
            />
          </Field>
        </MutationForm>
      )}
      {action === "edit" && row && (
        <MutationForm title="Edit draft profile" close={close} save={save}>
          {fields}
        </MutationForm>
      )}
      {action === "approve" && row && (
        <MutationForm
          title="Approve equipment profile"
          label="Approve"
          close={close}
          save={save}
        >
          <p>
            Lock this reviewed profile revision. This approval concerns
            documentation, not physical commissioning or permission to operate
            machinery.
          </p>
          <Field label="Approval reference">
            <input
              required
              maxLength={120}
              value={approval}
              onChange={(e) => setApproval(e.target.value)}
            />
          </Field>
        </MutationForm>
      )}
      {action === "retire" && row && (
        <MutationForm
          title="Retire equipment profile"
          label="Retire"
          close={close}
          save={save}
        >
          <p>Retire this revision? Its approval evidence remains available.</p>
        </MutationForm>
      )}
    </>
  );
}
