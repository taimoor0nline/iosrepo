"use client";
import { useState } from "react";
import { Eye, ArrowLeft, Download } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { Details, ErrorState, Field, IconButton, PageHeader } from "./Ui";
import { MutationForm, PageMutationForm } from "./Forms";
import { useIdentity } from "./Shell";

type Release = Audited & {
  projectId: string;
  profileRevision: string;
  projectCode: string;
  revision: number;
  releaseReference: string;
  modelId: string;
  modelVersion: string;
  cameraId: string;
  validUntil: string;
  manifestSha256: string;
  status: string;
  approvedBy: string | null;
  approvedAt: string | null;
  approvalReference: string | null;
  decisionReference: string;
};
type Detail = { release: Release; manifest: string; allowedActions: string[] };
const root = "vision-releases";
const names: Record<string, string> = {
  edit: "Edit draft",
  submit: "Submit for review",
  approve: "Approve",
  activate: "Activate",
  rollback: "Roll back to release",
  revoke: "Revoke",
};
const columns: Column<Release>[] = [
  {
    key: "releaseReference",
    label: "Release",
    sort: true,
    cell: (x) => x.releaseReference,
  },
  {
    key: "projectCode",
    label: "Project",
    sort: true,
    cell: (x) => x.projectCode,
  },
  { key: "revision", label: "Revision", sort: true, cell: (x) => x.revision },
  { key: "modelId", label: "Model", sort: true, cell: (x) => x.modelId },
  {
    key: "modelVersion",
    label: "Model version",
    sort: true,
    cell: (x) => x.modelVersion,
  },
  { key: "cameraId", label: "Camera", sort: true, cell: (x) => x.cameraId },
  { key: "status", label: "Status", sort: true, cell: (x) => x.status },
  {
    key: "validUntil",
    label: "Valid until",
    sort: true,
    cell: (x) => timestamp(x.validUntil),
  },
  ...auditColumns<Release>(),
];
export default function VisionReleases() {
  const me = useIdentity();
  const permitted =
    !me.isService &&
    !me.isPartner &&
    me.permissions.includes("registry.read") &&
    me.permissions.includes("engineering.manage");
  const [detail, setDetail] = useState<Detail | null>(null);
  const [editor, setEditor] = useState<"create" | "edit" | null>(null);
  const [manifest, setManifest] = useState("");
  const [action, setAction] = useState<string | null>(null);
  const [reference, setReference] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  async function open(id: string) {
    setError("");
    try {
      setDetail(await api<Detail>(root + "/" + id));
    } catch (e) {
      setError((e as Error).message);
    }
  }
  async function fetchActive() {
    if (!detail || busy) return;
    setBusy(true);
    setError("");
    try {
      const data = await api<{ manifest: string; manifestSha256: string }>(
        root + "/" + detail.release.id + "/selection",
      );
      const url = URL.createObjectURL(
        new Blob([data.manifest], { type: "application/json" }),
      );
      const link = document.createElement("a");
      link.href = url;
      link.download = detail.release.releaseReference + ".json";
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  async function save() {
    const result =
      editor === "edit" && detail
        ? await api<{ id: string }>(root + "/" + detail.release.id, "PUT", {
            manifest,
            version: detail.release.version,
          })
        : await api<{ id: string }>(root, "POST", { manifest });
    setEditor(null);
    setRefresh((n) => n + 1);
    await open(result.id);
  }
  async function transition() {
    if (!action || !detail) return;
    await api(root + "/" + detail.release.id + "/transition", "POST", {
      version: detail.release.version,
      action,
      reference,
    });
    setAction(null);
    setRefresh((n) => n + 1);
    await open(detail.release.id);
  }
  if (!permitted) return <ErrorState error="Access denied" />;
  if (editor)
    return (
      <PageMutationForm
        title={
          editor === "create"
            ? "Create vision release"
            : "Edit vision release draft"
        }
        close={() => setEditor(null)}
        save={save}
      >
        <div className="md:col-span-2 grid gap-3">
          <Field label="Qualified selection JSON file">
            <input
              type="file"
              accept=".json,application/json"
              onChange={async (e) => {
                const file = e.target.files?.[0];
                if (!file) return;
                if (file.size > 8192) {
                  setError("Selection JSON must be at most 8192 UTF-8 bytes.");
                  return;
                }
                try {
                  setManifest(await file.text());
                  setError("");
                } catch {
                  setError("Unable to read selection file.");
                }
              }}
            />
          </Field>
          {error && <ErrorState error={error} />}
          <Field label="Selection JSON">
            <textarea
              aria-label="Selection JSON"
              required
              maxLength={8192}
              rows={14}
              className="font-mono text-xs w-full"
              value={manifest}
              onChange={(e) => setManifest(e.target.value)}
            />
          </Field>
        </div>
      </PageMutationForm>
    );
  if (detail) {
    const r = detail.release;
    return (
      <>
        <PageHeader
          title={r.releaseReference}
          actions={
            <button
              className="btn"
              onClick={() => {
                setDetail(null);
                setError("");
              }}
            >
              <ArrowLeft size={16} /> Back
            </button>
          }
        />
        {error && <ErrorState error={error} retry={() => open(r.id)} />}
        <section className="panel p-4 grid gap-4">
          <Details
            values={[
              ["Project", r.projectCode],
              ["Revision", r.revision],
              ["Model", r.modelId],
              ["Model version", r.modelVersion],
              ["Camera", r.cameraId],
              ["Status", r.status],
              ["Valid until", timestamp(r.validUntil)],
              ["Profile revision", r.profileRevision],
              [
                "SHA-256",
                <span key="digest" className="break-all">
                  {r.manifestSha256}
                </span>,
              ],
              ["Approval reference", r.approvalReference || "—"],
              ["Approved at", r.approvedAt ? timestamp(r.approvedAt) : "—"],
              ["Last decision reference", r.decisionReference],
            ]}
          />
          <Field label="Qualified selection (read-only)">
            <textarea
              aria-label="Qualified selection (read-only)"
              readOnly
              rows={8}
              className="w-full font-mono text-xs"
              value={detail.manifest}
            />
          </Field>
          <div className="flex flex-wrap justify-end gap-2">
            {detail.allowedActions.map((a) => (
              <button
                key={a}
                className={a === "revoke" ? "btn text-red-700" : "btn"}
                onClick={() => {
                  setError("");
                  if (a === "edit") {
                    setManifest(detail.manifest);
                    setEditor("edit");
                  } else {
                    setReference("");
                    setAction(a);
                  }
                }}
              >
                {names[a]}
              </button>
            ))}
            {r.status === "active" && (
              <button
                disabled={busy}
                className="btn btn-primary"
                onClick={fetchActive}
              >
                <Download size={16} /> Download active selection
              </button>
            )}
          </div>
        </section>
        {action && (
          <MutationForm
            title={names[action]}
            label="Confirm"
            close={() => setAction(null)}
            save={transition}
          >
            {action === "approve" && (
              <p className="text-sm">
                Confirm independent verification of the qualified evidence and
                consent for this exact manifest digest.
              </p>
            )}
            {["activate", "rollback"].includes(action) && (
              <p className="text-sm">
                This changes the registry selection only. Local deployment
                remains operator-controlled.
              </p>
            )}
            {action === "revoke" && (
              <p className="text-sm">
                Revoking is irreversible and prevents new downloads of this
                selection. Remove it from any local deployment separately.
              </p>
            )}
            <Field label="Decision reference">
              <input
                required
                maxLength={120}
                pattern="[A-Za-z0-9_.:\-]+"
                value={reference}
                onChange={(e) => setReference(e.target.value)}
              />
            </Field>
          </MutationForm>
        )}
      </>
    );
  }
  return (
    <>
      <PageHeader
        title="Vision releases"
        create={() => {
          setError("");
          setManifest("");
          setEditor("create");
        }}
      />
      {error && <ErrorState error={error} />}
      <DataTable
        endpoint={root}
        columns={columns}
        sort="releaseReference"
        statuses={[
          "draft",
          "submitted",
          "approved",
          "active",
          "superseded",
          "revoked",
        ]}
        revision={refresh}
        actions={(x) => (
          <IconButton
            label={"View " + x.releaseReference}
            click={() => open(x.id)}
          >
            <Eye size={16} />
          </IconButton>
        )}
      />
    </>
  );
}
