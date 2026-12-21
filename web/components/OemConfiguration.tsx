"use client";
import { useEffect, useState } from "react";
import { ArrowLeft, Download, Pencil, Plus } from "lucide-react";
import { api, type Actor } from "../lib/api";
import {
  type OemData,
  type OemDecision,
  type OemRegistry,
  type OemRevision,
} from "../lib/oem";
import { timestamp } from "./DataTable";
import { MutationForm } from "./Forms";
import { Details, ErrorState, Field, PageHeader } from "./Ui";
import OemEditor from "./OemEditor";

const decisions = {
  approve: ["Approve draft", "Approval reference"],
  discard: ["Discard draft", "Discard reference"],
  retire: ["Retire configuration", "Retirement reference"],
};

function RevisionDetails({ revision: r }: { revision: OemRevision }) {
  const [names, setNames] = useState<Record<string, string>>({});
  useEffect(() => {
    const controller = new AbortController();
    const ids = [
      ...new Set([
        r.createdBy,
        r.updatedBy,
        ...(r.approvedBy ? [r.approvedBy] : []),
      ]),
    ];
    api<Actor[]>(
      "identity/actor-names?" +
        new URLSearchParams(ids.map((id) => ["id", id])),
      "GET",
      undefined,
      controller.signal,
    )
      .then((items) =>
        setNames(Object.fromEntries(items.map((x) => [x.id, x.displayName]))),
      )
      .catch(() => {});
    return () => controller.abort();
  }, [r.createdBy, r.updatedBy, r.approvedBy]);
  const actor = (id: string) => <span title={id}>{names[id] ?? id}</span>;
  const details: [string, React.ReactNode][] = [
    ["Change reference", r.reference],
    ["Created by", actor(r.createdBy)],
    ["Created at", timestamp(r.createdAt)],
    ["Updated by", actor(r.updatedBy)],
    ["Updated at", timestamp(r.updatedAt)],
  ];
  if (r.approvedBy)
    details.push(
      ["Approval reference", r.approvalReference],
      ["Approved by", actor(r.approvedBy)],
      ["Approved at", r.approvedAt ? timestamp(r.approvedAt) : "—"],
    );
  if (r.closureReference)
    details.push(["Closure reference", r.closureReference]);
  return (
    <>
      <Details values={details} />
      {r.parameters.length > 0 && (
        <section className="min-w-0">
          <h2 className="font-semibold">Parameters ({r.parameters.length})</h2>
          <dl className="divide-y divide-line">
            {r.parameters.map((p) => (
              <div
                key={p.key}
                className="grid gap-1 py-3 sm:grid-cols-[minmax(0,1fr)_2fr]"
              >
                <dt>
                  <bdi>{p.label}</bdi>
                  <span className="block text-muted">
                    {p.key} · {p.type}
                  </span>
                </dt>
                <dd className="min-w-0 whitespace-pre-wrap">
                  <bdi className={p.type === "json" ? "font-mono" : ""}>
                    {p.value}
                  </bdi>{" "}
                  {p.unit}
                </dd>
              </div>
            ))}
          </dl>
        </section>
      )}
      {r.signals.length > 0 && (
        <section className="min-w-0">
          <h2 className="font-semibold">Signals ({r.signals.length})</h2>
          <dl className="divide-y divide-line">
            {r.signals.map((s) => (
              <div
                key={s.key}
                className="grid gap-1 py-3 sm:grid-cols-[minmax(0,1fr)_2fr]"
              >
                <dt>
                  <bdi>{s.label}</bdi>
                  <span className="block text-muted">
                    {s.key} · {s.protocol}
                  </span>
                </dt>
                <dd className="min-w-0">
                  <bdi>{s.sourceRef}</bdi> · {s.unit}
                  <code className="block whitespace-pre-wrap">
                    {s.settings}
                  </code>
                </dd>
              </div>
            ))}
          </dl>
        </section>
      )}
    </>
  );
}

export default function OemConfiguration({
  profile,
  manage,
  close,
}: {
  profile: {
    id: string;
    assetCode: string;
    name: string;
    revision: number;
    lifecycle: string;
    approvedRevision: string | null;
  };
  manage: boolean;
  close: () => void;
}) {
  const path = "equipment-profiles/" + profile.id + "/oem";
  const [registry, setRegistry] = useState<OemRegistry | null>(null);
  const [error, setError] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [selected, setSelected] = useState("");
  const [editing, setEditing] = useState(false);
  const [decision, setDecision] = useState<OemDecision | null>(null);
  const [reference, setReference] = useState("");
  const [exporting, setExporting] = useState(false);
  useEffect(() => {
    const c = new AbortController();
    api<OemRegistry>(path, "GET", undefined, c.signal)
      .then((data) => {
        if (data.profileId !== profile.id)
          throw Error("The configuration belongs to another profile.");
        if (!c.signal.aborted) setRegistry(data);
      })
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [path, profile.id, refresh]);
  function reload() {
    setEditing(false);
    setDecision(null);
    setSelected("");
    setError("");
    setRegistry(null);
    setRefresh((v) => v + 1);
  }
  const header = (
    <PageHeader
      title="OEM configuration"
      actions={
        <button type="button" className="btn" onClick={close}>
          <ArrowLeft size={16} />
          Back
        </button>
      }
    />
  );
  if (!registry)
    return (
      <>
        {header}
        {error ? (
          <ErrorState error={error} retry={reload} />
        ) : (
          <p role="status">Loading configuration…</p>
        )}
      </>
    );
  const { draft, active, history, allowedActions, version, profileRevision } =
    registry;
  const context = [
    profile.assetCode,
    profile.name,
    "Profile " + profile.revision,
    registry.manufacturer,
    registry.model,
  ]
    .filter(Boolean)
    .join(" · ");
  const choices = [
    ...(draft ? [draft] : []),
    ...(active ? [active] : []),
    ...history,
  ];
  const view = choices.find((r) => r.id === selected) ?? choices[0];
  const canSave = manage && allowedActions.includes("save");
  const isCurrent =
    registry.canExport &&
    profile.lifecycle === "approved" &&
    profile.approvedRevision === profileRevision;
  async function change(
    action: OemDecision | "save",
    reason: string,
    data?: OemData,
  ) {
    if (!reason.trim()) throw Error("Enter a reference.");
    await api(path, "POST", {
      profileRevision,
      version,
      action,
      reference: reason.trim(),
      ...data,
    });
    reload();
  }
  async function download() {
    setExporting(true);
    setError("");
    try {
      const file = await api<{
        schemaVersion: number;
        kind: string;
        readOnly: boolean;
        profileId: string;
        profileRevision: string;
        revision: number;
      }>(path + "/export");
      if (
        file.schemaVersion !== 1 ||
        file.kind !== "oem-documentation" ||
        file.readOnly !== true ||
        file.profileId !== profile.id ||
        file.profileRevision !== profileRevision ||
        file.revision !== active?.revision
      )
        throw Error(
          "The approved configuration changed. Refresh before exporting.",
        );
      const url = URL.createObjectURL(
        new Blob([JSON.stringify(file, null, 2)], { type: "application/json" }),
      );
      const link = document.createElement("a");
      link.href = url;
      link.download = "oem-" + profile.id + "-r" + file.revision + ".json";
      link.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setExporting(false);
    }
  }
  if (editing && canSave)
    return (
      <OemEditor
        context={context}
        initial={draft ?? active}
        close={() => setEditing(false)}
        save={(reason, data) => change("save", reason, data)}
      />
    );
  return (
    <>
      {header}
      <section className="panel grid max-w-5xl min-w-0 gap-4 p-4 md:p-5 [overflow-wrap:anywhere]">
        <p className="font-semibold">{context}</p>
        <p className="text-muted">
          Read-only equipment documentation. Changes do not connect to equipment
          or authorize operation.
        </p>
        {error && <ErrorState error={error} retry={reload} />}
        <div className="flex flex-wrap items-end justify-between gap-3">
          {view ? (
            <Field label="Configuration revision">
              <select
                value={view.id}
                onChange={(e) => setSelected(e.target.value)}
              >
                {choices.map((r) => (
                  <option key={r.id} value={r.id}>
                    Revision {r.revision} · {r.state}
                  </option>
                ))}
              </select>
            </Field>
          ) : (
            <p>No OEM configuration recorded.</p>
          )}
          <div className="flex flex-wrap gap-2">
            {active && view === active && isCurrent && (
              <button
                type="button"
                className="btn"
                disabled={exporting}
                onClick={download}
              >
                <Download size={16} />
                Export JSON
              </button>
            )}
            {manage &&
              view &&
              (["discard", "retire", "approve"] as const).map(
                (action) =>
                  allowedActions.includes(action) &&
                  view === (action === "retire" ? active : draft) && (
                    <button
                      key={action}
                      type="button"
                      className={
                        action === "approve" ? "btn btn-primary" : "btn"
                      }
                      onClick={() => {
                        setReference("");
                        setDecision(action);
                      }}
                    >
                      {decisions[action][0]}
                    </button>
                  ),
              )}
            {canSave && (!draft || view === draft) && (
              <button
                className={
                  allowedActions.includes("approve") ? "btn" : "btn btn-primary"
                }
                type="button"
                onClick={() => setEditing(true)}
              >
                {draft ? (
                  <>
                    <Pencil size={16} />
                    Edit draft
                  </>
                ) : (
                  <>
                    <Plus size={16} />
                    Create draft
                  </>
                )}
              </button>
            )}
          </div>
        </div>
        {view && <RevisionDetails key={view.id} revision={view} />}
        {decision && view && (
          <MutationForm
            title={decisions[decision][0]}
            label={decisions[decision][0]}
            close={() => setDecision(null)}
            save={() => change(decision, reference)}
          >
            <p>
              {decisions[decision][0]} for {profile.assetCode}, revision{" "}
              {view.revision}?
            </p>
            <Field label={decisions[decision][1]}>
              <input
                required
                maxLength={120}
                value={reference}
                onChange={(e) => setReference(e.target.value)}
              />
            </Field>
          </MutationForm>
        )}
      </section>
    </>
  );
}
