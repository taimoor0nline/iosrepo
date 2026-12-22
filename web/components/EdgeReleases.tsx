"use client";
import { useEffect, useState } from "react";
import { Eye } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { ErrorState, Field, IconButton, Modal, PageHeader } from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";
import { useIdentity } from "./Shell";

type Release = Audited & {
  edgeId: string;
  gatewayCode: string;
  gatewayName: string;
  generation: number;
  sequence: number;
  leaseHours: number;
  approvalReference: string;
  status: string;
  deliveryId: string | null;
  payloadSha256: string | null;
  issuedAt: string | null;
  expiresAt: string | null;
  acknowledgedAt: string | null;
  restoreReleaseId: string | null;
};
const root = "edge-releases";
const columns: Column<Release>[] = [
  {
    key: "gatewayCode",
    label: "Gateway",
    sort: true,
    cell: (x) => x.gatewayCode,
  },
  { key: "sequence", label: "Release", sort: true, cell: (x) => x.sequence },
  {
    key: "generation",
    label: "Enrollment generation",
    sort: true,
    cell: (x) => x.generation,
  },
  {
    key: "leaseHours",
    label: "Lease (hours)",
    sort: true,
    cell: (x) => x.leaseHours,
  },
  {
    key: "approvalReference",
    label: "Approval reference",
    sort: true,
    cell: (x) => x.approvalReference,
  },
  { key: "status", label: "Status", sort: true, cell: (x) => x.status },
  {
    key: "acknowledgedAt",
    label: "Acknowledged at",
    sort: true,
    cell: (x) => (x.acknowledgedAt ? timestamp(x.acknowledgedAt) : "—"),
  },
  ...auditColumns<Release>(),
];

export default function EdgeReleases() {
  const actor = useIdentity();
  const permitted =
    !actor.isPartner &&
    !actor.isService &&
    actor.permissions.includes("identity.manage");
  const [enabled, setEnabled] = useState<boolean | null>(null);
  const [creating, setCreating] = useState(false);
  const [edgeId, setEdgeId] = useState("");
  const [leaseHours, setLeaseHours] = useState("24");
  const [reference, setReference] = useState("");
  const [prior, setPrior] = useState<{
    edgeId: string;
    gatewayVersion: string;
    release: Release | null;
  } | null>(null);
  const [approved, setApproved] = useState(false);
  const [detail, setDetail] = useState<Release | null>(null);
  const [restore, setRestore] = useState<{
    historical: Release;
    current: Release;
    gatewayVersion: string;
  } | null>(null);
  const [revision, setRevision] = useState(0);
  const [error, setError] = useState("");
  useEffect(() => {
    if (!permitted) return;
    const c = new AbortController();
    api<{ enabled: boolean }>(
      "edge-management/settings",
      "GET",
      undefined,
      c.signal,
    )
      .then((x) => setEnabled(x.enabled))
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [permitted]);
  useEffect(() => {
    if (!creating || !edgeId) return;
    const c = new AbortController();
    api<{ gatewayVersion: string; release: Release | null }>(
      root + "/gateway/" + edgeId,
      "GET",
      undefined,
      c.signal,
    )
      .then((x) =>
        setPrior({
          edgeId,
          gatewayVersion: x.gatewayVersion,
          release: x.release,
        }),
      )
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [creating, edgeId]);
  if (!permitted) return <ErrorState error="Access denied" />;

  async function view(id: string) {
    try {
      setError("");
      setDetail(await api<Release>(root + "/" + id));
    } catch (e) {
      setError((e as Error).message);
    }
  }
  async function compare(row: Release) {
    try {
      setError("");
      const latest = await api<{
        gatewayVersion: string;
        release: Release | null;
      }>(root + "/gateway/" + row.edgeId);
      if (
        !latest.release ||
        latest.release.id === row.id ||
        latest.release.generation !== row.generation ||
        latest.release.status === "generation-ended"
      )
        throw Error(
          "The enrollment generation changed. Refresh and review the gateway.",
        );
      setRestore({
        historical: row,
        current: latest.release,
        gatewayVersion: latest.gatewayVersion,
      });
      setDetail(null);
    } catch (e) {
      setDetail(null);
      setError((e as Error).message);
    }
  }
  async function issue() {
    if (!prior || prior.edgeId !== edgeId || !approved)
      throw new Error("Review the current release and confirm approval first.");
    const saved = await api<{ id: string }>(root, "POST", {
      edgeId,
      expectedGatewayVersion: prior.gatewayVersion,
      previousReleaseId: prior.release?.id ?? null,
      leaseHours: Number(leaseHours),
      approvalReference: reference,
    });
    setCreating(false);
    setRevision((x) => x + 1);
    await view(saved.id);
  }
  return (
    <>
      <PageHeader
        title="Edge configuration releases"
        create={
          enabled
            ? () => {
                setError("");
                setEdgeId("");
                setPrior(null);
                setLeaseHours("24");
                setReference("");
                setApproved(false);
                setCreating(true);
              }
            : undefined
        }
        actions={
          enabled ? (
            <button className="btn" onClick={() => setRevision((x) => x + 1)}>
              Refresh
            </button>
          ) : undefined
        }
      />
      {error && <ErrorState error={error} />}
      {enabled === null && !error && (
        <p role="status">Loading gateway settings…</p>
      )}
      {enabled === false && (
        <p className="panel p-4">
          Edge configuration is disabled by the deployment administrator.
        </p>
      )}
      {enabled && (
        <DataTable
          endpoint={root}
          columns={columns}
          sort="gatewayCode"
          revision={revision}
          statuses={[
            "pending",
            "awaiting-acknowledgement",
            "acknowledged",
            "superseded",
            "generation-ended",
            "expired",
          ]}
          actions={(x) => (
            <IconButton
              label={"View " + x.gatewayCode + " release " + x.sequence}
              click={() => view(x.id)}
            >
              <Eye size={16} />
            </IconButton>
          )}
        />
      )}
      {creating && (
        <MutationForm
          title="Issue approved configuration"
          close={() => setCreating(false)}
          save={issue}
          label="Issue release"
        >
          <Lookup
            endpoint="edge-management"
            label="Gateway"
            value={edgeId}
            status="active"
            change={(value) => {
              setEdgeId(value);
              setPrior(null);
              setApproved(false);
              setError("");
            }}
          />
          {edgeId && (
            <p className="text-sm" role="status">
              {prior?.edgeId === edgeId
                ? prior.release
                  ? "Current release: " +
                    prior.release.sequence +
                    " (" +
                    prior.release.status +
                    ")"
                  : "No managed release yet."
                : "Loading current release…"}
            </p>
          )}
          <Field label="Offline configuration validity (hours)">
            <select
              value={leaseHours}
              onChange={(e) => {
                setLeaseHours(e.target.value);
                setApproved(false);
              }}
            >
              <option value="1">1 hour</option>
              <option value="6">6 hours</option>
              <option value="24">24 hours</option>
            </select>
          </Field>
          <Field label="Approval reference">
            <input
              required
              maxLength={120}
              pattern="[A-Za-z0-9_.:\-]+"
              value={reference}
              onChange={(e) => {
                setReference(e.target.value);
                setApproved(false);
              }}
            />
          </Field>
          <label className="flex gap-2 items-start text-sm">
            <input
              type="checkbox"
              checked={approved}
              required
              onChange={(e) => setApproved(e.target.checked)}
            />
            I confirm site approval for this read-only configuration. It
            supersedes the previous release.
          </label>
        </MutationForm>
      )}
      {restore && (
        <RestoreLease
          selection={restore}
          close={() => setRestore(null)}
          done={async (id) => {
            setRestore(null);
            setRevision((x) => x + 1);
            await view(id);
          }}
        />
      )}
      {detail && (
        <Modal
          title={detail.gatewayCode + " release " + detail.sequence}
          close={() => setDetail(null)}
        >
          <RecordDetails
            record={detail}
            fields={[
              ["Gateway", detail.gatewayName],
              ["Enrollment generation", detail.generation],
              ["Read-only configuration lease", detail.leaseHours + " hours"],
              ["Approval reference", detail.approvalReference],
              ["Restored from release ID", detail.restoreReleaseId ?? "—"],
              ["Status", detail.status],
              [
                "Delivery",
                detail.issuedAt ? timestamp(detail.issuedAt) : "Not downloaded",
              ],
              [
                "Expires at",
                detail.expiresAt ? timestamp(detail.expiresAt) : "—",
              ],
              [
                "Acknowledged at",
                detail.acknowledgedAt
                  ? timestamp(detail.acknowledgedAt)
                  : "Not acknowledged",
              ],
              [
                "Payload SHA-256",
                <span key="digest" className="break-all">
                  {detail.payloadSha256 ?? "—"}
                </span>,
              ],
              [
                "Acknowledgement scope",
                "Verified gateway cache only; not equipment commissioning.",
              ],
            ]}
          />
          {detail.status === "superseded" && detail.acknowledgedAt && (
            <button
              type="button"
              className="btn mt-4"
              onClick={() => compare(detail)}
            >
              Compare and restore lease
            </button>
          )}
        </Modal>
      )}
    </>
  );
}

function RestoreLease({
  selection,
  close,
  done,
}: {
  selection: { historical: Release; current: Release; gatewayVersion: string };
  close: () => void;
  done: (id: string) => Promise<void>;
}) {
  const [reference, setReference] = useState("");
  const [approved, setApproved] = useState(false);
  const { historical, current, gatewayVersion } = selection;
  return (
    <MutationForm
      title="Compare and restore lease"
      close={close}
      label="Issue restored lease"
      save={async () => {
        if (!approved) throw Error("Confirm site approval.");
        const result = await api<{ id: string }>(root, "POST", {
          edgeId: historical.edgeId,
          expectedGatewayVersion: gatewayVersion,
          previousReleaseId: current.id,
          restoreReleaseId: historical.id,
          leaseHours: historical.leaseHours,
          approvalReference: reference,
        });
        await done(result.id);
      }}
    >
      <div className="grid gap-3 sm:grid-cols-2">
        <section className="panel p-3">
          <h3 className="font-semibold">Current release {current.sequence}</h3>
          <p>{current.leaseHours} hours</p>
        </section>
        <section className="panel p-3">
          <h3 className="font-semibold">
            Restore release {historical.sequence}
          </h3>
          <p>{historical.leaseHours} hours</p>
        </section>
      </div>
      <p className="text-sm">
        A new read-only lease will be signed. Earlier configurations and
        credentials are not reactivated.
      </p>
      <Field label="Approval reference">
        <input
          required
          maxLength={120}
          pattern="[A-Za-z0-9_.:\-]+"
          value={reference}
          onChange={(e) => {
            setReference(e.target.value);
            setApproved(false);
          }}
        />
      </Field>
      <label className="flex gap-2 items-start text-sm">
        <input
          type="checkbox"
          required
          checked={approved}
          onChange={(e) => setApproved(e.target.checked)}
        />
        I confirm site approval for this restored lease.
      </label>
    </MutationForm>
  );
}
