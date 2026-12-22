"use client";
import { useEffect, useState, type FormEvent } from "react";
import { Download, RefreshCw } from "lucide-react";
import { api } from "../lib/api";
import { useIdentity } from "./Shell";
import OperationalAlerts from "./OperationalAlerts";
import WorkspaceHealth from "./WorkspaceHealth";
import { Details, ErrorState, Field, PageHeader } from "./Ui";

type Recovery = {
  checkedAt: string;
  auditExportEnabled: boolean;
  corePlatform: {
    state: string;
    verifiedAt: string | null;
    expiresAt: string | null;
  };
  simvora: { state: string };
  usage: {
    state: string;
    pending: number | null;
    accepted: number | null;
    expired: number | null;
    mappingConflict: number | null;
    lastAttemptAt: string | null;
    lastAcceptedAt: string | null;
    lastFailedPendingAt: string | null;
    attention: string;
  };
  retention: { lastRunAt: string | null; attention: string };
};
type ExportEnvelope = {
  schemaVersion: number;
  algorithm: string;
  keyId: string;
  payload: string;
  signature: string;
};

const labels: Record<string, string> = {
  none: "No attention required",
  disabled: "Disabled",
  unmapped: "Not mapped",
  unavailable: "Unavailable",
  "mapping-review": "Mapping review required",
  expired: "Expired receipts",
  "retry-pending": "Retry pending",
  pending: "Pending",
  overdue: "Overdue",
  active: "Active",
  available: "Available",
  connected: "Connected",
};
function label(value: string) {
  return labels[value] || value;
}
function utc(value: string | null) {
  return value
    ? new Date(value).toISOString().replace("T", " ").slice(0, 19) + " UTC"
    : "—";
}
function number(value: number | null) {
  return value === null ? "—" : value.toLocaleString();
}

export default function Operations() {
  const me = useIdentity();
  if (
    me.isService ||
    me.isPartner ||
    !me.permissions.includes("identity.manage")
  )
    return <ErrorState error="Access denied" />;
  return <OperationsPanel />;
}

function OperationsPanel() {
  const [status, setStatus] = useState<Recovery | null>(null);
  const [error, setError] = useState("");
  const [exportError, setExportError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [revision, setRevision] = useState(0);
  const today = new Date().toISOString().slice(0, 10);
  const [from, setFrom] = useState(today);
  const [to, setTo] = useState(today);
  useEffect(() => {
    const abort = new AbortController();
    api<Recovery>("workspace/provider-recovery", "GET", undefined, abort.signal)
      .then((response) => {
        setStatus(response);
        setError("");
      })
      .catch((e) => {
        if (!abort.signal.aborted) {
          setStatus(null);
          setError(e.message);
        }
      });
    return () => abort.abort();
  }, [revision]);

  async function download(event: FormEvent) {
    event.preventDefault();
    if (busy || !status?.auditExportEnabled) return;
    setExportError("");
    setMessage("");
    const start = Date.parse(from + "T00:00:00Z");
    const end = Date.parse(to + "T00:00:00Z");
    if (
      !Number.isFinite(start) ||
      !Number.isFinite(end) ||
      from > to ||
      to > today ||
      end - start > 30 * 86400000
    ) {
      setExportError(
        "Select up to 31 UTC calendar days, ending no later than today.",
      );
      return;
    }
    setBusy(true);
    try {
      const envelope = await api<ExportEnvelope>(
        "workspace/audit-export",
        "POST",
        { from, to },
      );
      if (
        envelope.schemaVersion !== 1 ||
        envelope.algorithm !== "ECDSA-P256-SHA256-DER" ||
        !/^[a-f0-9]{64}$/.test(envelope.keyId) ||
        !envelope.payload ||
        !envelope.signature
      ) {
        throw Error("Unexpected signed export. No file was prepared.");
      }
      const url = URL.createObjectURL(
        new Blob([JSON.stringify(envelope)], { type: "application/json" }),
      );
      const link = document.createElement("a");
      link.href = url;
      link.download = "axonforge-audit-" + from + "-" + to + ".json";
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
      setMessage(
        "Signed export prepared. Verify with the independently trusted public key.",
      );
    } catch (e) {
      setExportError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="grid gap-4 min-w-0">
      <PageHeader
        title="Operations"
        actions={
          <button
            className="btn"
            type="button"
            onClick={() => {
              setStatus(null);
              setRevision((r) => r + 1);
            }}
          >
            <RefreshCw size={16} aria-hidden /> Refresh
          </button>
        }
      />
      <WorkspaceHealth revision={revision} />
      <OperationalAlerts revision={revision} />
      {error ? (
        <ErrorState error={error} retry={() => setRevision((r) => r + 1)} />
      ) : !status ? (
        <p role="status" className="text-sm text-muted">
          Loading operations...
        </p>
      ) : (
        <>
          <p className="text-xs text-muted">Checked {utc(status.checkedAt)}</p>
          <div className="grid gap-4 lg:grid-cols-2 min-w-0">
            <section className="rounded-lg border border-line bg-white p-4 grid gap-3 text-sm min-w-0">
              <h2 className="font-semibold text-base">Provider recovery</h2>
              <Details
                values={[
                  ["CorePlatform", label(status.corePlatform.state)],
                  ["Verified", utc(status.corePlatform.verifiedAt)],
                  ["Expires", utc(status.corePlatform.expiresAt)],
                  ["Simvora", label(status.simvora.state)],
                ]}
              />
            </section>
            <section className="rounded-lg border border-line bg-white p-4 grid gap-3 text-sm min-w-0">
              <h2 className="font-semibold text-base">Usage delivery</h2>
              <Details
                values={[
                  ["State", label(status.usage.state)],
                  ["Attention", label(status.usage.attention)],
                  ["Pending", number(status.usage.pending)],
                  ["Accepted", number(status.usage.accepted)],
                  ["Expired", number(status.usage.expired)],
                  ["Mapping conflicts", number(status.usage.mappingConflict)],
                  ["Last attempt", utc(status.usage.lastAttemptAt)],
                  ["Last accepted", utc(status.usage.lastAcceptedAt)],
                  ["Failed pending", utc(status.usage.lastFailedPendingAt)],
                ]}
              />
            </section>
          </div>
          <section className="rounded-lg border border-line bg-white p-4 grid gap-3 text-sm">
            <h2 className="font-semibold text-base">Scheduled retention</h2>
            <Details
              values={[
                ["Attention", label(status.retention.attention)],
                ["Last run", utc(status.retention.lastRunAt)],
              ]}
            />
          </section>
          <section className="rounded-lg border border-line bg-white p-4 grid gap-3">
            <h2 className="font-semibold text-base">Signed audit export</h2>
            {!status.auditExportEnabled ? (
              <p className="text-sm text-muted">Signing key not configured.</p>
            ) : (
              <form onSubmit={download} className="grid gap-3">
                <fieldset
                  disabled={busy}
                  className="grid gap-3 sm:grid-cols-[1fr_1fr_auto] items-end min-w-0"
                >
                  <Field label="From (UTC)">
                    <input
                      type="date"
                      required
                      value={from}
                      max={today}
                      onChange={(e) => {
                        setFrom(e.target.value);
                        setMessage("");
                        setExportError("");
                      }}
                    />
                  </Field>
                  <Field label="Through (UTC)">
                    <input
                      type="date"
                      required
                      value={to}
                      min={from}
                      max={today}
                      onChange={(e) => {
                        setTo(e.target.value);
                        setMessage("");
                        setExportError("");
                      }}
                    />
                  </Field>
                  <button className="btn btn-primary" type="submit">
                    <Download size={16} aria-hidden /> Download
                  </button>
                </fieldset>
                {exportError && <ErrorState error={exportError} />}
                {message && (
                  <p role="status" className="text-sm text-muted">
                    {message}
                  </p>
                )}
              </form>
            )}
          </section>
        </>
      )}
    </div>
  );
}
