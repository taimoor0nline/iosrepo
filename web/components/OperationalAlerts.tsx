"use client";
import { useEffect, useState } from "react";
import { api } from "../lib/api";
import { Details, ErrorState } from "./Ui";

type Lane = {
  category: string;
  evidence: string;
  incidentId: string | null;
  openedAt: string | null;
  closedAt: string | null;
  initialEmailId: string | null;
  escalationEmailId: string | null;
};
type Status = {
  workerEnabled: boolean;
  emailEnabled: boolean;
  intervalMinutes: number;
  escalationMinutes: number;
  enabled: boolean;
  recipientId: string | null;
  recipientAvailable: boolean;
  version: string | null;
  checkedAt: string | null;
  nextCheckAt: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  lanes: Lane[];
};

const categories: Record<string, string> = {
  coreplatform: "CorePlatform",
  simvora: "Simvora",
  usage: "Usage delivery",
  retention: "Scheduled retention",
};
const date = (value: string | null) =>
  value
    ? new Date(value).toISOString().replace("T", " ").slice(0, 19) + " UTC"
    : "—";

export default function OperationalAlerts({ revision }: { revision: number }) {
  const [status, setStatus] = useState<Status | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const abort = new AbortController();
    api<Status>("workspace/operational-alerts", "GET", undefined, abort.signal)
      .then((next) => {
        setStatus(next);
        setError("");
      })
      .catch((e) => {
        if (!abort.signal.aborted) setError(e.message);
      });
    return () => abort.abort();
  }, [revision]);

  async function configure(enabled: boolean) {
    if (busy || !status) return;
    setBusy(true);
    setError("");
    try {
      setStatus(
        await api<Status>("workspace/operational-alerts", "PUT", {
          enabled,
          version: status.version,
        }),
      );
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="rounded-lg border border-line bg-white p-4 grid gap-3 text-sm min-w-0">
      <h2 className="font-semibold text-base">Operational alerts</h2>
      <p className="text-muted">
        Advisory email only; not a safety alarm or equipment monitor.
      </p>
      {error && <ErrorState error={error} />}
      {status ? (
        <>
          <Details
            values={[
              ["Workspace schedule", status.enabled ? "Enabled" : "Disabled"],
              [
                "Deployment worker",
                status.workerEnabled ? "Enabled" : "Disabled",
              ],
              ["Email service", status.emailEnabled ? "Enabled" : "Disabled"],
              [
                "Recipient",
                !status.recipientId
                  ? "Not configured"
                  : status.recipientAvailable
                    ? "Verified administrator"
                    : "No longer eligible",
              ],
              ["Check interval", status.intervalMinutes + " minutes"],
              [
                "Escalation",
                status.escalationMinutes + " minutes of continuous attention",
              ],
              ["Last checked", date(status.checkedAt)],
              ["Next check", date(status.nextCheckAt)],
            ]}
          />
          <div className="flex flex-wrap gap-2">
            {status.workerEnabled && status.emailEnabled && (
              <button
                className="btn btn-primary"
                type="button"
                disabled={busy}
                onClick={() => configure(true)}
              >
                {status.enabled
                  ? "Set me as recipient"
                  : "Enable alerts to my verified email"}
              </button>
            )}
            {status.enabled && (
              <button
                className="btn"
                type="button"
                disabled={busy}
                onClick={() => configure(false)}
              >
                Disable alerts
              </button>
            )}
          </div>
          {status.lanes.length > 0 && (
            <div className="grid gap-2 sm:grid-cols-2">
              {status.lanes.map((lane) => (
                <div
                  key={lane.category}
                  className="min-w-0 rounded border border-line p-3 grid gap-2"
                >
                  <h3 className="font-medium">
                    {categories[lane.category] || lane.category}
                  </h3>
                  <Details
                    values={[
                      ["Evidence", lane.evidence],
                      [
                        "Incident",
                        lane.openedAt && !lane.closedAt
                          ? "Open"
                          : lane.closedAt
                            ? "Closed"
                            : "None",
                      ],
                      ["Opened", date(lane.openedAt)],
                      ["Closed", date(lane.closedAt)],
                      [
                        "Initial notification",
                        lane.initialEmailId
                          ? "Recorded in email history"
                          : "Not queued",
                      ],
                      [
                        "Escalation notification",
                        lane.escalationEmailId
                          ? "Recorded in email history"
                          : "Not queued",
                      ],
                    ]}
                  />
                </div>
              ))}
            </div>
          )}
        </>
      ) : !error ? (
        <p className="text-muted">Loading alert schedule...</p>
      ) : null}
    </section>
  );
}
