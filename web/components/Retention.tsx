"use client";
import { useState } from "react";
import { Eye, Pencil, Trash2 } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { Field, IconButton, Modal, PageHeader, ErrorState } from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
type Policy = Audited & {
  channelId: string;
  channelCode: string;
  retentionDays: number;
  enabled: boolean;
  lastPurgeAt: string | null;
  totalPurged: number;
};
type Preview = {
  id: string;
  version: string;
  cutoff: string;
  eligible: number;
  more: boolean;
};
const root = "telemetry-retention";
const columns: Column<Policy>[] = [
  {
    key: "channelCode",
    label: "Channel",
    sort: true,
    cell: (x) => x.channelCode,
  },
  {
    key: "retentionDays",
    label: "Keep days",
    sort: true,
    cell: (x) => x.retentionDays,
  },
  {
    key: "enabled",
    label: "Status",
    sort: true,
    cell: (x) => (x.enabled ? "Enabled" : "Disabled"),
  },
  {
    key: "lastPurgeAt",
    label: "Last purge",
    sort: true,
    cell: (x) => (x.lastPurgeAt ? timestamp(x.lastPurgeAt) : "—"),
  },
  {
    key: "totalPurged",
    label: "Samples purged",
    sort: true,
    cell: (x) => x.totalPurged,
  },
  ...auditColumns<Policy>(),
];
export default function Retention() {
  const [row, setRow] = useState<Policy | null>(null),
    [action, setAction] = useState<"create" | "edit" | "view" | "purge" | null>(
      null,
    );
  const [channel, setChannel] = useState(""),
    [days, setDays] = useState(365),
    [enabled, setEnabled] = useState(false);
  const [preview, setPreview] = useState<Preview | null>(null),
    [error, setError] = useState(""),
    [notice, setNotice] = useState(""),
    [confirm, setConfirm] = useState(""),
    [revision, setRevision] = useState(0),
    [busy, setBusy] = useState(false);
  function close() {
    setRow(null);
    setAction(null);
    setPreview(null);
    setError("");
    setConfirm("");
  }
  function open(a: typeof action, r: Policy | null = null) {
    setRow(r);
    setAction(a);
    setChannel(r?.channelId ?? "");
    setDays(r?.retentionDays ?? 365);
    setEnabled(r?.enabled ?? false);
    setPreview(null);
    setError("");
    setNotice("");
    setConfirm("");
  }
  async function load(r: Policy) {
    open("purge", r);
    setBusy(true);
    try {
      setPreview(await api<Preview>(root + "/" + r.id + "/preview"));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  function saved() {
    close();
    setRevision((v) => v + 1);
  }
  async function save() {
    if (action === "create")
      await api(root, "POST", {
        channelId: channel,
        retentionDays: days,
        enabled,
      });
    else if (row && action === "edit")
      await api(root + "/" + row.id, "PUT", {
        version: row.version,
        retentionDays: days,
        enabled,
      });
    if (row && action === "purge" && preview) {
      const r = await api<{ purged: number }>(
        root + "/" + row.id + "/purge",
        "POST",
        {
          version: preview.version,
          cutoff: preview.cutoff,
          confirmation: confirm,
        },
      );
      setNotice(
        r.purged + " historical samples purged; sequence keys retained.",
      );
    }
    saved();
  }
  return (
    <>
      <PageHeader title="Telemetry retention" create={() => open("create")} />
      <p className="text-sm mb-3">
        Policies do not delete data automatically. Export required evidence
        before confirming a bounded purge.
      </p>
      {notice && (
        <p role="status" className="panel p-3 mb-3">
          {notice}
        </p>
      )}
      <DataTable
        endpoint={root}
        columns={columns}
        sort="channelCode"
        statuses={["enabled", "disabled"]}
        revision={revision}
        actions={(r) => (
          <>
            <IconButton
              label={"View " + r.channelCode}
              click={() => open("view", r)}
            >
              <Eye size={16} />
            </IconButton>
            <IconButton
              label={"Edit " + r.channelCode}
              click={() => open("edit", r)}
            >
              <Pencil size={16} />
            </IconButton>
            {r.enabled && (
              <IconButton
                label={"Preview purge " + r.channelCode}
                click={() => void load(r)}
              >
                <Trash2 size={16} />
              </IconButton>
            )}
          </>
        )}
      />
      {(action === "create" || action === "edit") && (
        <MutationForm
          title={
            action === "create"
              ? "Create retention policy"
              : "Edit retention policy"
          }
          close={close}
          save={save}
        >
          {action === "create" && (
            <Lookup
              endpoint="channels"
              label="Channel"
              value={channel}
              change={setChannel}
            />
          )}
          <Field label="Retention days">
            <input
              type="number"
              required
              min={8}
              max={3650}
              value={days}
              onChange={(e) => setDays(Number(e.target.value))}
            />
          </Field>
          <Field label="Enable manual purge">
            <select
              value={String(enabled)}
              onChange={(e) => setEnabled(e.target.value === "true")}
            >
              <option value="false">Disabled</option>
              <option value="true">Enabled</option>
            </select>
          </Field>
        </MutationForm>
      )}
      {action === "view" && row && (
        <Modal title={row.channelCode} close={close}>
          <RecordDetails
            record={row}
            fields={[
              ["Retention days", String(row.retentionDays)],
              ["Enabled", row.enabled ? "Yes" : "No"],
              [
                "Last purge",
                row.lastPurgeAt ? timestamp(row.lastPurgeAt) : "—",
              ],
              ["Samples purged", String(row.totalPurged)],
            ]}
          />
        </Modal>
      )}
      {action === "purge" &&
        row &&
        (!preview ? (
          <Modal title="Preview purge" close={close} busy={busy}>
            {busy ? (
              <p role="status">Checking eligible samples…</p>
            ) : (
              <ErrorState error={error} />
            )}
          </Modal>
        ) : (
          <MutationForm
            title={"Purge history — " + row.channelCode}
            label="Purge"
            close={close}
            save={save}
          >
            <p>
              <strong>
                {preview.eligible.toLocaleString()}
                {preview.more ? "+" : ""}
              </strong>{" "}
              eligible samples before {timestamp(preview.cutoff)}. At most
              10,000 will be purged. This permanently removes stored values and
              quality. Export needed evidence first.
            </p>
            <Field label="Type PURGE to confirm">
              <input
                required
                pattern="PURGE"
                value={confirm}
                onChange={(e) => setConfirm(e.target.value)}
              />
            </Field>
          </MutationForm>
        ))}
    </>
  );
}
