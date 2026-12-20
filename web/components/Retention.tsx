"use client";
import { useEffect, useState } from "react";
import { Eye, Pencil, Trash2, CalendarClock, RefreshCw } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import {
  Field,
  IconButton,
  Modal,
  PageHeader,
  ErrorState,
  Details,
} from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
type Policy = Audited & {
  channelId: string;
  channelCode: string;
  retentionDays: number;
  enabled: boolean;
  lastPurgeAt: string | null;
  totalPurged: number;
  scheduleEnabled: boolean;
  evidenceHold: boolean;
  lastScheduledAt: string | null;
  nextScheduledAt: string | null;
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
  {
    key: "scheduleEnabled",
    label: "Scheduled",
    sort: true,
    cell: (x) => (x.scheduleEnabled ? "Enabled" : "Disabled"),
  },
  {
    key: "evidenceHold",
    label: "Evidence hold",
    sort: true,
    cell: (x) => (x.evidenceHold ? "Held" : "—"),
  },
  {
    key: "nextScheduledAt",
    label: "Next scheduled",
    sort: true,
    cell: (x) => (x.nextScheduledAt ? timestamp(x.nextScheduledAt) : "—"),
  },
  ...auditColumns<Policy>(),
];
type Capacity = {
  calculatedAt: string;
  approvedChannels: number;
  configuredDailySamples: number;
  scheduledChannels: number;
  evidenceHeldChannels: number;
  channelsWithoutScheduledRetention: number;
  scheduledAboveDailyPurgeLimit: number;
  dailyPurgeLimit: number;
  fixtureReceived: number;
  measuredReceived: number;
  fixtureCountCapped: boolean;
  measuredCountCapped: boolean;
  scheduledWorkerEnabled: boolean;
};
function CapacityPanel() {
  const [data, setData] = useState<Capacity | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function refresh() {
    if (busy) return;
    setBusy(true);
    setError("");
    setData(null);
    try {
      setData(await api<Capacity>(root + "/capacity"));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  const fmt = (value: number, capped = false) =>
    (capped ? "At least " : "") + value.toLocaleString();
  return (
    <section className="panel p-4 mb-4">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">Telemetry capacity review</h2>
        <button className="btn" onClick={refresh} disabled={busy}>
          <RefreshCw size={16} />
          {busy ? "Calculating…" : data ? "Refresh" : "Calculate"}
        </button>
      </div>
      {error && <ErrorState error={error} />}
      {data && (
        <>
          <Details
            values={[
              ["Approved channels", fmt(data.approvedChannels)],
              ["Configured peak samples/day", fmt(data.configuredDailySamples)],
              [
                "Fixture records received (last 24 h)",
                fmt(data.fixtureReceived, data.fixtureCountCapped),
              ],
              [
                "Measured-source records received (last 24 h)",
                fmt(data.measuredReceived, data.measuredCountCapped),
              ],
              ["Scheduled channels", fmt(data.scheduledChannels)],
              ["Evidence-held channels", fmt(data.evidenceHeldChannels)],
              [
                "Channels without effective schedule",
                fmt(data.channelsWithoutScheduledRetention),
              ],
              [
                "Schedules above daily purge limit",
                fmt(data.scheduledAboveDailyPurgeLimit),
              ],
              [
                "Maximum scheduled purge/channel/day",
                fmt(data.dailyPurgeLimit),
              ],
              ["Calculated at", timestamp(data.calculatedAt)],
            ]}
          />
          {data.scheduledAboveDailyPurgeLimit > 0 && (
            <p role="status" className="text-sm mt-3">
              Configured collection can exceed the scheduled deletion budget.
              Review retention and actual throughput.
            </p>
          )}
          {!data.scheduledWorkerEnabled && (
            <p className="text-sm mt-2">
              Automatic deletion is disabled by deployment.
            </p>
          )}
          <p className="text-xs text-muted mt-2">
            Configured peak is a planning estimate, not measured throughput.
            Received counts include retained records only.
          </p>
        </>
      )}
    </section>
  );
}
export default function Retention() {
  const [row, setRow] = useState<Policy | null>(null),
    [action, setAction] = useState<
      "create" | "edit" | "view" | "purge" | "schedule" | null
    >(null);
  const [channel, setChannel] = useState(""),
    [days, setDays] = useState(365),
    [enabled, setEnabled] = useState(false);
  const [schedule, setSchedule] = useState(false),
    [hold, setHold] = useState(false),
    [worker, setWorker] = useState<boolean | null>(null),
    [workerError, setWorkerError] = useState("");
  useEffect(() => {
    const abort = new AbortController();
    api<{ workerEnabled: boolean }>(
      root + "/status",
      "GET",
      undefined,
      abort.signal,
    )
      .then((r) => setWorker(r.workerEnabled))
      .catch((e) => {
        if (!abort.signal.aborted) setWorkerError(e.message);
      });
    return () => abort.abort();
  }, []);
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
    setSchedule(r?.scheduleEnabled ?? false);
    setHold(r?.evidenceHold ?? false);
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
    if (row && action === "schedule")
      await api(root + "/" + row.id + "/schedule", "PUT", {
        version: row.version,
        scheduleEnabled: schedule,
        evidenceHold: hold,
        confirmation: confirm,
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
        {worker === null
          ? "Scheduled worker status unavailable."
          : worker
            ? "Scheduled worker enabled by deployment."
            : "Scheduled worker disabled by deployment."}{" "}
        Export required evidence before enabling deletion.
      </p>
      {workerError && <ErrorState error={workerError} />}
      {notice && (
        <p role="status" className="panel p-3 mb-3">
          {notice}
        </p>
      )}
      <CapacityPanel key={revision} />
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
            <IconButton
              label={"Retention schedule " + r.channelCode}
              click={() => open("schedule", r)}
            >
              <CalendarClock size={16} />
            </IconButton>
            {r.enabled && !r.evidenceHold && (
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
          {action === "edit" && row?.scheduleEnabled && (
            <p>
              Changing policy settings disables the schedule until explicitly
              reauthorized.
            </p>
          )}
          <Field label="Enable retention">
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
              ["Scheduled", row.scheduleEnabled ? "Enabled" : "Disabled"],
              ["Evidence hold", row.evidenceHold ? "Held" : "Not held"],
              [
                "Last scheduled run",
                row.lastScheduledAt ? timestamp(row.lastScheduledAt) : "—",
              ],
              [
                "Next scheduled run",
                row.nextScheduledAt ? timestamp(row.nextScheduledAt) : "—",
              ],
            ]}
          />
        </Modal>
      )}
      {action === "schedule" && row && (
        <MutationForm
          title={"Retention schedule — " + row.channelCode}
          close={close}
          save={save}
        >
          <Field label="Automatic daily purge">
            <select
              value={String(schedule)}
              onChange={(e) => setSchedule(e.target.value === "true")}
            >
              <option value="false">Disabled</option>
              <option value="true" disabled={!row.enabled}>
                Enabled
              </option>
            </select>
          </Field>
          <Field label="Evidence hold">
            <select
              value={String(hold)}
              onChange={(e) => setHold(e.target.value === "true")}
            >
              <option value="true">Hold all history</option>
              <option value="false">No hold</option>
            </select>
          </Field>
          <p className="text-sm">
            A hold blocks manual and scheduled deletion. An enabled schedule
            removes at most 10,000 eligible samples per day, beginning no
            earlier than 24 hours after authorization, if the deployment worker
            is enabled.
          </p>
          {schedule && (
            <Field label="Type SCHEDULE to authorize deletion">
              <input
                required
                pattern="SCHEDULE"
                value={confirm}
                onChange={(e) => setConfirm(e.target.value)}
              />
            </Field>
          )}
        </MutationForm>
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
