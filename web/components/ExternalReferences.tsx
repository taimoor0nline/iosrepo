"use client";
import { useState } from "react";
import { Eye, Pencil, Ban, FileDown } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, type Column } from "./DataTable";
import { Field, IconButton, Modal, PageHeader } from "./Ui";
import { MutationForm, PageMutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
import { useIdentity } from "./Shell";
import { AssetHandoffDialog } from "./Handoff";
type Row = Audited & {
  assetId: string;
  assetCode: string;
  systemType: string;
  systemName: string;
  externalId: string;
  reference: string;
  lifecycle: string;
};
const root = "integrations/external-references";
const initial = {
  assetId: "",
  systemType: "eam",
  systemName: "",
  externalId: "",
  reference: "",
};
const columns: Column<Row>[] = [
  { key: "assetCode", label: "Asset", sort: true, cell: (x) => x.assetCode },
  {
    key: "systemType",
    label: "System type",
    sort: true,
    cell: (x) => x.systemType.toUpperCase(),
  },
  {
    key: "systemName",
    label: "External system",
    sort: true,
    cell: (x) => x.systemName,
  },
  {
    key: "externalId",
    label: "External ID",
    sort: true,
    cell: (x) => x.externalId,
  },
  { key: "lifecycle", label: "Status", sort: true, cell: (x) => x.lifecycle },
  ...auditColumns<Row>(),
];
export default function ExternalReferences() {
  const manage = useIdentity().permissions.includes("identity.manage");
  const [action, setAction] = useState<
      "create" | "edit" | "view" | "retire" | "export" | null
    >(null),
    [row, setRow] = useState<Row | null>(null),
    [form, setForm] = useState(initial),
    [revision, setRevision] = useState(0);
  function open(a: typeof action, r: Row | null = null) {
    setAction(a);
    setRow(r);
    setForm(
      r
        ? {
            assetId: r.assetId,
            systemType: r.systemType,
            systemName: r.systemName,
            externalId: r.externalId,
            reference: r.reference,
          }
        : initial,
    );
  }
  function close() {
    setAction(null);
    setRow(null);
  }
  function update(key: keyof typeof initial, value: string) {
    setForm((f) => ({ ...f, [key]: value }));
  }
  async function save() {
    const data = {
      systemType: form.systemType,
      systemName: form.systemName,
      externalId: form.externalId,
      reference: form.reference,
    };
    if (action === "create")
      await api(root, "POST", { assetId: form.assetId, data });
    else if (action === "edit" && row)
      await api(root + "/" + row.id, "PUT", { version: row.version, data });
    else if (action === "retire" && row)
      await api(root + "/" + row.id + "/retire", "POST", {
        version: row.version,
      });
    close();
    setRevision((v) => v + 1);
  }
  if (action === "create" || action === "edit")
    return (
      <PageMutationForm
        title={
          action === "create"
            ? "Create external reference"
            : "Edit external reference"
        }
        close={close}
        save={save}
      >
        {action === "create" && (
          <Lookup
            endpoint="assets"
            label="Asset"
            value={form.assetId}
            change={(v) => update("assetId", v)}
          />
        )}
        <Field label="System type">
          <select
            value={form.systemType}
            onChange={(e) => update("systemType", e.target.value)}
          >
            {["eam", "cmms", "erp", "scada", "simvora", "perception"].map(
              (x) => (
                <option key={x} value={x}>
                  {x}
                </option>
              ),
            )}
          </select>
        </Field>
        <Field label="External system name">
          <input
            required
            maxLength={120}
            value={form.systemName}
            onChange={(e) => update("systemName", e.target.value)}
          />
        </Field>
        <Field label="External object ID">
          <input
            required
            maxLength={200}
            value={form.externalId}
            onChange={(e) => update("externalId", e.target.value)}
          />
        </Field>
        <Field label="Document / contract reference">
          <input
            required
            maxLength={200}
            value={form.reference}
            onChange={(e) => update("reference", e.target.value)}
          />
        </Field>
      </PageMutationForm>
    );
  return (
    <>
      <PageHeader
        title="External asset references"
        create={manage ? () => open("create") : undefined}
      />
      <DataTable
        endpoint={root}
        columns={columns}
        sort="assetCode"
        statuses={["active", "retired"]}
        revision={revision}
        actions={(r) => (
          <>
            <IconButton
              label={"View " + r.externalId}
              click={() => open("view", r)}
            >
              <Eye size={16} />
            </IconButton>
            {manage && r.lifecycle === "active" && (
              <>
                <IconButton
                  label={"Edit " + r.externalId}
                  click={() => open("edit", r)}
                >
                  <Pencil size={16} />
                </IconButton>
                <IconButton
                  label={"Retire " + r.externalId}
                  click={() => open("retire", r)}
                >
                  <Ban size={16} />
                </IconButton>
              </>
            )}
            <IconButton
              label={"Export asset " + r.assetCode}
              click={() => open("export", r)}
            >
              <FileDown size={16} />
            </IconButton>
          </>
        )}
      />
      {row && action === "view" && (
        <Modal title={row.externalId} close={close}>
          <RecordDetails
            record={row}
            fields={[
              ["Asset", row.assetCode],
              ["System type", row.systemType],
              ["External system", row.systemName],
              ["Reference", row.reference],
              ["Status", row.lifecycle],
            ]}
          />
        </Modal>
      )}
      {row && action === "retire" && (
        <MutationForm
          title="Retire external reference"
          close={close}
          save={save}
          label="Retire"
        >
          <p>
            Retire this mapping; it will no longer be included in new handoff
            packages.
          </p>
        </MutationForm>
      )}
      {row && action === "export" && (
        <AssetHandoffDialog
          id={row.assetId}
          code={row.assetCode}
          close={close}
        />
      )}
    </>
  );
}
