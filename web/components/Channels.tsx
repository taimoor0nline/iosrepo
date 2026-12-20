"use client";

import { useState, type FormEvent } from "react";
import { Eye, ShieldCheck, Ban, CopyPlus } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, type Column } from "./DataTable";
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
import ChannelTemplateReuse from "./ChannelTemplateReuse";

type Channel = Audited & {
  code: string;
  name: string;
  assetId: string;
  gatewayId: string;
  siteId: string;
  protocol: string;
  sourceRef: string;
  unit: string;
  sourceKind: string;
  minIntervalSeconds: number;
  lifecycle: string;
  approvalReference?: string;
  approvedRevision?: string;
  templateChannelId?: string;
  templateChannelRevision?: string;
  templateSourceProfileId?: string;
  templateSourceProfileRevision?: string;
  templateTargetProfileId?: string;
  templateTargetProfileRevision?: string;
  templateCompatibilityReference?: string;
};
const root = "channels";
const initial = {
  code: "",
  name: "",
  assetId: "",
  gatewayId: "",
  protocol: "mqtt",
  sourceRef: "",
  unit: "",
  sourceKind: "fixture",
  minIntervalSeconds: 5,
};
type Form = typeof initial;
const columns: Column<Channel>[] = [
  { key: "code", label: "Code", sort: true, cell: (x) => x.code },
  { key: "name", label: "Name", sort: true, cell: (x) => x.name },
  { key: "protocol", label: "Protocol", sort: true, cell: (x) => x.protocol },
  { key: "sourceKind", label: "Provenance", cell: (x) => x.sourceKind },
  { key: "unit", label: "Unit", sort: true, cell: (x) => x.unit },
  {
    key: "lifecycle",
    label: "Lifecycle",
    sort: true,
    cell: (x) => x.lifecycle,
  },
  ...auditColumns<Channel>(),
];
export default function Channels() {
  const [action, setAction] = useState<
    "create" | "view" | "approve" | "retire" | "reuse" | null
  >(null);
  const [row, setRow] = useState<Channel | null>(null);
  const [revision, setRevision] = useState(0);
  const [approval, setApproval] = useState("");
  const [form, setForm] = useState<Form>(initial);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  function update<K extends keyof Form>(key: K, value: Form[K]) {
    setForm((f) => ({ ...f, [key]: value }));
  }
  function close() {
    setAction(null);
    setRow(null);
    setError("");
  }
  function saved() {
    close();
    setRevision((n) => n + 1);
  }
  function open(a: typeof action, x: Channel | null = null) {
    setRow(x);
    setAction(a);
    setApproval("");
    setForm(initial);
  }
  async function create(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await api(root, "POST", form);
      saved();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  async function transition() {
    if (!row || (action !== "approve" && action !== "retire")) return;
    await api(root + "/" + row.id + "/" + action, "POST", {
      version: row.version,
      ...(action === "approve" ? { approvalReference: approval } : {}),
    });
    saved();
  }
  if (action === "reuse" && row)
    return <ChannelTemplateReuse source={row} close={close} saved={saved} />;
  if (action === "create")
    return (
      <>
        <PageHeader title="Create observation channel" />
        <form onSubmit={create} className="panel p-5 max-w-4xl grid gap-4">
          {error && <ErrorState error={error} />}
          <fieldset disabled={busy} className="grid md:grid-cols-2 gap-4">
            <Field label="Code">
              <input
                required
                maxLength={64}
                value={form.code}
                onChange={(e) => update("code", e.target.value)}
              />
            </Field>
            <Field label="Name">
              <input
                required
                maxLength={200}
                value={form.name}
                onChange={(e) => update("name", e.target.value)}
              />
            </Field>
            <Lookup
              endpoint="assets"
              label="Asset"
              value={form.assetId}
              change={(v) => update("assetId", v)}
            />
            <Lookup
              endpoint="edge-management"
              label="Gateway"
              value={form.gatewayId}
              change={(v) => update("gatewayId", v)}
            />
            <Field label="Protocol">
              <select
                value={form.protocol}
                onChange={(e) => update("protocol", e.target.value)}
              >
                <option value="mqtt">MQTT</option>
                <option value="opc-ua">OPC UA via approved gateway</option>
                <option value="modbus-rtu">
                  Modbus RTU via approved gateway
                </option>
                <option value="modbus-tcp">Modbus TCP</option>
              </select>
            </Field>
            <Field label="Approved gateway signal reference">
              <input
                required
                maxLength={120}
                pattern="[A-Za-z0-9_.-]+"
                value={form.sourceRef}
                onChange={(e) => update("sourceRef", e.target.value)}
              />
            </Field>
            <Field label="Unit">
              <input
                required
                maxLength={32}
                value={form.unit}
                onChange={(e) => update("unit", e.target.value)}
              />
            </Field>
            <Field label="Provenance">
              <select
                value={form.sourceKind}
                onChange={(e) => update("sourceKind", e.target.value)}
              >
                <option value="fixture">Fixture</option>
                <option value="measured">
                  Measured (requires approved gateway evidence)
                </option>
              </select>
            </Field>
            <Field label="Minimum interval (seconds)">
              <input
                type="number"
                required
                min={1}
                max={3600}
                value={form.minIntervalSeconds}
                onChange={(e) =>
                  update("minIntervalSeconds", Number(e.target.value))
                }
              />
            </Field>
          </fieldset>
          <p className="text-sm text-muted">
            Draft mappings do not enable physical control or certify the signal.
            Use a gateway and asset at the same site.
          </p>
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
      <PageHeader title="Observation channels" create={() => open("create")} />
      <DataTable
        endpoint={root}
        columns={columns}
        sort="code"
        statuses={["draft", "approved", "retired"]}
        revision={revision}
        actions={(x) => (
          <>
            <IconButton label={"View " + x.code} click={() => open("view", x)}>
              <Eye size={16} />
            </IconButton>
            {x.lifecycle === "draft" && (
              <IconButton
                label={"Approve " + x.code}
                click={() => open("approve", x)}
              >
                <ShieldCheck size={16} />
              </IconButton>
            )}
            {x.lifecycle === "approved" && (
              <IconButton
                label={"Reuse mapping " + x.code}
                click={() => open("reuse", x)}
              >
                <CopyPlus size={16} />
              </IconButton>
            )}
            {x.lifecycle !== "retired" && (
              <IconButton
                label={"Retire " + x.code}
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
              ["Code", row.code],
              ["Asset", row.assetId],
              ["Gateway", row.gatewayId],
              ["Site", row.siteId],
              ["Protocol", row.protocol],
              ["Signal reference", row.sourceRef],
              ["Unit", row.unit],
              ["Provenance", row.sourceKind],
              ["Minimum interval (seconds)", String(row.minIntervalSeconds)],
              ["Lifecycle", row.lifecycle],
              ["Approval reference", row.approvalReference ?? "—"],
              ["Approved revision", row.approvedRevision ?? "—"],
              ["Template source mapping", row.templateChannelId ?? "—"],
              ["Template source revision", row.templateChannelRevision ?? "—"],
              ["Source profile", row.templateSourceProfileId ?? "—"],
              [
                "Source profile revision",
                row.templateSourceProfileRevision ?? "—",
              ],
              ["Target profile", row.templateTargetProfileId ?? "—"],
              [
                "Target profile revision",
                row.templateTargetProfileRevision ?? "—",
              ],
              [
                "Compatibility reference",
                row.templateCompatibilityReference ?? "—",
              ],
            ]}
          />
        </Modal>
      )}
      {row && (action === "approve" || action === "retire") && (
        <MutationForm
          title={
            action === "approve"
              ? "Approve observation channel"
              : "Retire observation channel"
          }
          label={action === "approve" ? "Approve" : "Retire"}
          close={close}
          save={transition}
        >
          {action === "approve" ? (
            <>
              <p>
                Confirm the reviewed read-only mapping and its authorization
                reference. This does not certify hardware or authorize writes.
              </p>
              <Field label="Approval reference">
                <input
                  required
                  maxLength={120}
                  value={approval}
                  onChange={(e) => setApproval(e.target.value)}
                />
              </Field>
            </>
          ) : (
            <p>
              Retire this mapping permanently? The gateway will no longer
              receive it.
            </p>
          )}
        </MutationForm>
      )}
    </>
  );
}
