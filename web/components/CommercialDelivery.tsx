"use client";
import { useEffect, useState } from "react";
import { RefreshCw } from "lucide-react";
import { api } from "../lib/api";
import { Details, ErrorState } from "./Ui";
import UsageReconciliation from "./UsageReconciliation";

type Directory = {
  state: string;
  revision: string | null;
  issuedAt: string | null;
  activeSubjects: number | null;
  inactiveSubjects: number | null;
};
type Delivery = {
  state: string;
  metricCode: string | null;
  pending: number;
  accepted: number;
  expired: number;
  mappingConflict: number;
};
export default function CommercialDelivery() {
  const [directory, setDirectory] = useState<Directory | null>(null);
  const [delivery, setDelivery] = useState<Delivery | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    const abort = new AbortController();
    Promise.all([
      api<Directory>(
        "workspace/commercial-directory",
        "GET",
        undefined,
        abort.signal,
      ),
      api<Delivery>("workspace/usage-delivery", "GET", undefined, abort.signal),
    ])
      .then(([d, u]) => {
        setDirectory(d);
        setDelivery(u);
        setError("");
      })
      .catch((e) => {
        if (!abort.signal.aborted) setError(e.message);
      });
    return () => abort.abort();
  }, [revision]);
  async function submit() {
    if (busy || delivery?.state !== "enabled") return;
    setBusy(true);
    setError("");
    try {
      setDelivery(await api<Delivery>("workspace/usage-delivery", "POST"));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <section className="panel p-5 max-w-3xl grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">CorePlatform integration</h2>
        <button
          className="btn"
          disabled={busy}
          onClick={() => setRevision((v) => v + 1)}
        >
          <RefreshCw size={16} /> Refresh
        </button>
      </div>
      {error && <ErrorState error={error} />}
      {directory ? (
        <Details
          values={[
            ["Directory", directory.state],
            ...(directory.state === "verified"
              ? [
                  ["Active subjects", String(directory.activeSubjects)] as [
                    string,
                    string,
                  ],
                  ["Inactive subjects", String(directory.inactiveSubjects)] as [
                    string,
                    string,
                  ],
                  [
                    "Verified at",
                    new Date(directory.issuedAt!).toLocaleString(),
                  ] as [string, string],
                ]
              : []),
          ]}
        />
      ) : (
        !error && <p role="status">Checking directory…</p>
      )}
      {delivery && (
        <Details
          values={[
            ["Usage delivery", delivery.state],
            ...(delivery.state === "enabled"
              ? [
                  ["Metric", delivery.metricCode!] as [string, string],
                  ["Pending", String(delivery.pending)] as [string, string],
                  ["Accepted", String(delivery.accepted)] as [string, string],
                  ["Expired (review required)", String(delivery.expired)] as [
                    string,
                    string,
                  ],
                  [
                    "Mapping conflicts (review required)",
                    String(delivery.mappingConflict),
                  ] as [string, string],
                ]
              : []),
          ]}
        />
      )}
      {delivery?.state === "enabled" && (
        <div className="flex justify-end">
          <button
            type="button"
            className="btn btn-primary"
            disabled={busy || !delivery.pending}
            onClick={submit}
          >
            {busy ? "Submitting…" : "Submit next 5 measured captures"}
          </button>
        </div>
      )}
      {delivery?.state === "enabled" && (
        <p className="text-sm text-muted">
          Retry pending deliveries after 30 seconds.
        </p>
      )}
      {delivery?.state === "enabled" && (
        <UsageReconciliation
          snapshot={[
            revision,
            delivery.metricCode,
            delivery.accepted,
            delivery.pending,
            delivery.expired,
            delivery.mappingConflict,
          ].join("/")}
        />
      )}
    </section>
  );
}
