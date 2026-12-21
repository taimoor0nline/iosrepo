"use client";
import { useState, type FormEvent } from "react";
import { api } from "../lib/api";
import { usageQuery } from "../lib/provider-workflows";
import { Details, ErrorState, Field } from "./Ui";

const outcomes = {
  matched: "All measured captures match CorePlatform receipts.",
  discrepancy: "Review the missing, unexpected or conflicting receipts.",
  empty: "No measured usage in this period.",
  disabled: "Usage delivery is disabled.",
  unmapped: "This workspace needs a CorePlatform tenant mapping.",
  unconfigured:
    "Configure a CorePlatform usage read credential for this workspace.",
  unavailable:
    "CorePlatform usage is unavailable. Check the connection and try again.",
  "scope-mismatch": "The provider tenant does not match this workspace.",
  "limit-exceeded": "Too many receipts. Select a shorter period.",
};
const labels = [
  ["expected", "Measured captures"],
  ["accepted", "Accepted locally"],
  ["provider", "CorePlatform receipts"],
  ["matched", "Matched"],
  ["missing", "Missing at CorePlatform"],
  ["unexpected", "Unexpected at CorePlatform"],
  ["conflicts", "Conflicts"],
  ["pending", "Pending submission"],
  ["expired", "Expired"],
] as const;
type Report = {
  state: keyof typeof outcomes;
  metricCode: string | null;
  from: string;
  to: string;
  invoiceSettlement: string;
} & Record<(typeof labels)[number][0], number | null>;

export default function UsageReconciliation({
  snapshot,
}: {
  snapshot: string;
}) {
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [result, setResult] = useState<{
    snapshot: string;
    report: Report;
  } | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const today = new Date().toISOString().slice(0, 10);
  const report = result?.snapshot === snapshot ? result.report : null;

  async function compare(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setError("");
    setResult(null);
    setBusy(true);
    try {
      const query = usageQuery(from, to, today);
      const response = await api<Report>(
        "workspace/usage-reconciliation?" + query,
      );
      if (
        response.from !== from ||
        response.to !== to ||
        response.invoiceSettlement !== "not-established" ||
        !Object.hasOwn(outcomes, response.state)
      )
        throw Error(
          "Unexpected usage report. Check the selected dates and retry.",
        );
      setResult({ snapshot, report: response });
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="grid gap-3 border-t border-line pt-4">
      <h3 className="font-semibold">Usage reconciliation</h3>
      <p className="text-sm text-muted">
        Compare measured captures with CorePlatform for up to 31 days, including
        both UTC dates. Invoice settlement is handled separately.
      </p>
      <form
        onSubmit={compare}
        onChange={() => {
          setError("");
          setResult(null);
        }}
      >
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
              onChange={(e) => setFrom(e.target.value)}
            />
          </Field>
          <Field label="Through (UTC)">
            <input
              type="date"
              required
              value={to}
              min={from}
              max={today}
              onChange={(e) => setTo(e.target.value)}
            />
          </Field>
          <button type="submit" className="btn">
            {busy ? "Comparing…" : "Compare usage"}
          </button>
        </fieldset>
      </form>
      {error && <ErrorState error={error} />}
      {report && (
        <>
          <p role="status" className="text-sm font-medium">
            {outcomes[report.state]}
          </p>
          {["matched", "discrepancy", "empty"].includes(report.state) && (
            <Details
              values={labels.map(([key, label]) => [
                label,
                report[key]?.toLocaleString() ?? "—",
              ])}
            />
          )}
        </>
      )}
    </div>
  );
}
