"use client";
import { useState } from "react";
import { Eye, Ban, Check, Mail, ArrowLeft } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { Field, IconButton, PageHeader } from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
import { useIdentity } from "./Shell";

type Rule = Audited & {
  name: string;
  channelCode: string;
  channelId: string;
  sourceKind: string;
  approvedRevision: string;
  unit: string;
  direction: string;
  threshold: number;
  severity: string;
  lifecycle: string;
  triggered: boolean;
  lastObservedAt: string | null;
};
type Event = Audited & {
  name: string;
  channelCode: string;
  sourceKind: string;
  unit: string;
  severity: string;
  direction: string;
  threshold: number;
  value: number;
  observedAt: string;
  status: string;
  observationId: string;
  ruleId: string;
  acknowledgment: string | null;
  acknowledgedAt: string | null;
  createdBy: string;
};
const ruleColumns: Column<Rule>[] = [
  { key: "name", label: "Rule", sort: true, cell: (x) => x.name },
  {
    key: "channelCode",
    label: "Channel",
    sort: true,
    cell: (x) => x.channelCode,
  },
  { key: "sourceKind", label: "Source", sort: true, cell: (x) => x.sourceKind },
  {
    key: "threshold",
    label: "Threshold",
    sort: true,
    cell: (x) => x.direction + " " + x.threshold + " " + x.unit,
  },
  { key: "severity", label: "Severity", sort: true, cell: (x) => x.severity },
  { key: "lifecycle", label: "Status", sort: true, cell: (x) => x.lifecycle },
  {
    key: "lastObservedAt",
    label: "Last evaluated",
    sort: true,
    cell: (x) => (x.lastObservedAt ? timestamp(x.lastObservedAt) : "—"),
  },
  ...auditColumns<Rule>(),
];
const eventColumns: Column<Event>[] = [
  { key: "name", label: "Rule", sort: true, cell: (x) => x.name },
  {
    key: "channelCode",
    label: "Channel",
    sort: true,
    cell: (x) => x.channelCode,
  },
  { key: "sourceKind", label: "Source", sort: true, cell: (x) => x.sourceKind },
  { key: "severity", label: "Severity", sort: true, cell: (x) => x.severity },
  {
    key: "value",
    label: "Observed value",
    sort: true,
    cell: (x) => x.value + " " + x.unit,
  },
  {
    key: "observedAt",
    label: "Observed at",
    sort: true,
    cell: (x) => timestamp(x.observedAt),
  },
  { key: "status", label: "Status", sort: true, cell: (x) => x.status },
  ...auditColumns<Event>().map((c) =>
    c.key === "createdBy" ? { ...c, cell: () => "System" } : c,
  ),
];
const initial = {
  name: "",
  channelId: "",
  direction: "above",
  threshold: "",
  severity: "notice",
};
export default function Advisories({ events = false }: { events?: boolean }) {
  const manage = useIdentity().permissions.includes("identity.manage");
  const [action, setAction] = useState<
      "create" | "view" | "retire" | "acknowledge" | "notify-self" | null
    >(null),
    [rule, setRule] = useState<Rule | null>(null),
    [event, setEvent] = useState<Event | null>(null),
    [form, setForm] = useState(initial),
    [note, setNote] = useState(""),
    [revision, setRevision] = useState(0),
    [notice, setNotice] = useState("");
  const root = events ? "advisories/events" : "advisories/rules";
  function close() {
    setAction(null);
    setRule(null);
    setEvent(null);
    setNote("");
  }
  function saved() {
    close();
    setRevision((v) => v + 1);
  }
  function open(
    a: typeof action,
    r: Rule | null = null,
    e: Event | null = null,
  ) {
    setAction(a);
    setRule(r);
    setEvent(e);
    setNote("");
    setNotice("");
    setForm(initial);
  }
  function patch(key: keyof typeof initial, value: string) {
    setForm((f) => ({ ...f, [key]: value }));
  }
  async function save() {
    if (action === "create")
      await api(root, "POST", { ...form, threshold: Number(form.threshold) });
    else if (action === "retire" && rule)
      await api(root + "/" + rule.id + "/retire", "POST", {
        version: rule.version,
      });
    else if (action === "acknowledge" && event)
      await api(root + "/" + event.id + "/acknowledge", "POST", {
        version: event.version,
        note,
      });
    else if (action === "notify-self" && event) {
      await api(root + "/" + event.id + "/notify-self", "POST");
      setNotice(
        "Email queued to your verified address. Check Email delivery history.",
      );
    }
    saved();
  }
  if (action === "view" && rule)
    return (
      <>
        <PageHeader title={rule.name} />
        <div className="panel p-5 max-w-4xl grid gap-4">
          <IconButton label="Back to register" click={close}>
            <ArrowLeft size={18} />
          </IconButton>
          <RecordDetails
            record={rule}
            fields={[
              ["Channel", rule.channelCode],
              ["Source", rule.sourceKind],
              ["Approved revision", rule.approvedRevision],
              [
                "Threshold",
                rule.direction + " " + rule.threshold + " " + rule.unit,
              ],
              ["Severity", rule.severity],
              ["Lifecycle", rule.lifecycle],
              [
                "Last evaluated",
                rule.lastObservedAt
                  ? timestamp(rule.lastObservedAt)
                  : "Not evaluated",
              ],
              [
                "Last evaluated state",
                rule.lastObservedAt
                  ? rule.triggered
                    ? "Threshold exceeded"
                    : "Normal"
                  : "Unknown",
              ],
            ]}
          />
        </div>
      </>
    );
  if (action === "view" && event)
    return (
      <>
        <PageHeader title={event.name} />
        <div className="panel p-5 max-w-4xl grid gap-4">
          <IconButton label="Back to register" click={close}>
            <ArrowLeft size={18} />
          </IconButton>
          <RecordDetails
            record={{ ...event, createdBy: event.createdBy ?? "System" }}
            fields={[
              ["Channel", event.channelCode],
              ["Source", event.sourceKind],
              ["Severity", event.severity],
              ["Observed at", timestamp(event.observedAt)],
              ["Observation", event.observationId],
              [
                "Threshold",
                event.direction + " " + event.threshold + " " + event.unit,
              ],
              ["Value", String(event.value) + " " + event.unit],
              ["Status", event.status],
              ["Acknowledgment", event.acknowledgment ?? "—"],
              [
                "Acknowledged at",
                event.acknowledgedAt ? timestamp(event.acknowledgedAt) : "—",
              ],
            ]}
          />
        </div>
      </>
    );
  return (
    <>
      <PageHeader
        title={events ? "Advisory events" : "Advisory rules"}
        create={!events && manage ? () => open("create") : undefined}
      />
      <p className="text-sm mb-3">
        Non-safety advisories only. Historical, bad-quality and out-of-order
        samples do not trigger events. Acknowledgment records review, not
        resolution.
      </p>
      {notice && (
        <p role="status" className="panel p-3 mb-3">
          {notice}
        </p>
      )}
      {events ? (
        <DataTable
          endpoint={root}
          columns={eventColumns}
          sort="createdAt"
          statuses={["unacknowledged", "acknowledged"]}
          revision={revision}
          actions={(e) => (
            <>
              <IconButton
                label={"View " + e.name}
                click={() => open("view", null, e)}
              >
                <Eye size={16} />
              </IconButton>
              {manage && e.status === "unacknowledged" && (
                <IconButton
                  label={"Acknowledge " + e.name}
                  click={() => open("acknowledge", null, e)}
                >
                  <Check size={16} />
                </IconButton>
              )}
              {manage && (
                <IconButton
                  label={"Email reminder " + e.name}
                  click={() => open("notify-self", null, e)}
                >
                  <Mail size={16} />
                </IconButton>
              )}
            </>
          )}
        />
      ) : (
        <DataTable
          endpoint={root}
          columns={ruleColumns}
          sort="name"
          statuses={["active", "retired"]}
          revision={revision}
          actions={(r) => (
            <>
              <IconButton
                label={"View " + r.name}
                click={() => open("view", r)}
              >
                <Eye size={16} />
              </IconButton>
              {manage && r.lifecycle === "active" && (
                <IconButton
                  label={"Retire " + r.name}
                  click={() => open("retire", r)}
                >
                  <Ban size={16} />
                </IconButton>
              )}
            </>
          )}
        />
      )}
      {action === "create" && (
        <MutationForm title="Create advisory rule" close={close} save={save}>
          <Field label="Name">
            <input
              required
              maxLength={200}
              value={form.name}
              onChange={(e) => patch("name", e.target.value)}
            />
          </Field>
          <Lookup
            endpoint="channels"
            status="approved"
            showUnit
            label="Approved observation channel"
            value={form.channelId}
            change={(v) => patch("channelId", v)}
          />
          <Field label="Threshold direction">
            <select
              value={form.direction}
              onChange={(e) => patch("direction", e.target.value)}
            >
              <option value="above">Above</option>
              <option value="below">Below</option>
            </select>
          </Field>
          <Field label="Threshold (channel unit)">
            <input
              type="number"
              step="any"
              required
              value={form.threshold}
              onChange={(e) => patch("threshold", e.target.value)}
            />
          </Field>
          <Field label="Severity">
            <select
              value={form.severity}
              onChange={(e) => patch("severity", e.target.value)}
            >
              <option value="notice">Notice</option>
              <option value="warning">Warning</option>
            </select>
          </Field>
        </MutationForm>
      )}
      {action === "retire" && rule && (
        <MutationForm
          title="Retire rule"
          label="Retire"
          close={close}
          save={save}
        >
          <p>
            Stop further evaluation and preserve recorded events. To change a
            threshold, create a new rule.
          </p>
        </MutationForm>
      )}
      {action === "acknowledge" && event && (
        <MutationForm
          title="Acknowledge advisory"
          label="Acknowledge"
          close={close}
          save={save}
        >
          <Field label="Review note">
            <input
              required
              maxLength={500}
              value={note}
              onChange={(e) => setNote(e.target.value)}
            />
          </Field>
        </MutationForm>
      )}
      {action === "notify-self" && event && (
        <MutationForm
          title="Email reminder"
          label="Queue email"
          close={close}
          save={save}
        >
          <p>
            Queue a reminder for your verified email address. This notification
            is not a safety alarm.
          </p>
        </MutationForm>
      )}
    </>
  );
}
