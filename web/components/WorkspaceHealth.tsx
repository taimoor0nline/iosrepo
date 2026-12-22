"use client";
import { useEffect, useState } from "react";
import { api } from "../lib/api";
import { Details, ErrorState } from "./Ui";

type Health = {
  checkedAt: string;
  registeredGateways: number;
  pendingGateways: number;
  activeGateways: number;
  revokedGateways: number;
  recentlySeenGateways: number;
  staleOrUnseenGateways: number;
  recentlyDegradedGateways: number;
  lastSeenAt: string | null;
};
export default function WorkspaceHealth({ revision }: { revision: number }) {
  const [health, setHealth] = useState<Health | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    const abort = new AbortController();
    api<Health>("workspace/health-summary", "GET", undefined, abort.signal)
      .then((x) => {
        setHealth(x);
        setError("");
      })
      .catch((e) => {
        if (!abort.signal.aborted) {
          setHealth(null);
          setError(e.message);
        }
      });
    return () => abort.abort();
  }, [revision]);
  return (
    <section className="rounded-lg border border-line bg-white p-4 grid gap-3 text-sm">
      <h2 className="font-semibold text-base">Gateway communication health</h2>
      {error ? (
        <ErrorState error={error} />
      ) : health ? (
        <Details
          values={[
            ["Checked (UTC)", new Date(health.checkedAt).toISOString()],
            ["Registered", health.registeredGateways],
            ["Pending enrollment", health.pendingGateways],
            ["Active", health.activeGateways],
            ["Revoked", health.revokedGateways],
            ["Seen in last 90 seconds", health.recentlySeenGateways],
            ["Stale or unseen active gateways", health.staleOrUnseenGateways],
            ["Recently reported degraded", health.recentlyDegradedGateways],
            [
              "Last seen (UTC)",
              health.lastSeenAt
                ? new Date(health.lastSeenAt).toISOString()
                : "—",
            ],
          ]}
        />
      ) : (
        <p className="text-muted">Loading gateway health…</p>
      )}
      <p className="text-xs text-muted">
        Heartbeat evidence only; not an equipment safety or commissioning
        status.
      </p>
    </section>
  );
}
