"use client";
import { useState, type FormEvent } from "react";
import { ArrowLeft } from "lucide-react";
import Link from "next/link";
import { api } from "../lib/api";
import { ErrorState, Field, FormActions, IconButton, PageHeader } from "./Ui";

const scenarios = [
  ["handover", "Operator authority handover"],
  ["duplicate-and-stale", "Duplicate, out-of-order and stale input"],
  ["lease-expiry", "Virtual lease expiry"],
  ["link-loss", "Simulated link loss"],
  ["local-authority-withdrawal", "Withdrawal of local authority"],
] as const;
type Step = {
  tick: number;
  event: string;
  actor: string;
  expected: string;
  actual: string;
};
type Receipt = {
  id: string;
  version: string;
  result: { scenario: string; passed: boolean; steps: Step[] };
};
export default function VirtualRehearsal({
  project,
  close,
  saved,
}: {
  project: { id: string; name: string; version: string };
  close: () => void;
  saved: () => void;
}) {
  const [code, setCode] = useState(""),
    [name, setName] = useState(""),
    [scenario, setScenario] = useState<string>("handover");
  const [busy, setBusy] = useState(false),
    [error, setError] = useState(""),
    [receipt, setReceipt] = useState<Receipt | null>(null);
  async function run(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      const data = await api<Receipt>(
        "engineering/project/" + project.id + "/run-rehearsal",
        "POST",
        { version: project.version, scenario, code, name },
      );
      setReceipt(data);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  if (receipt)
    return (
      <>
        <PageHeader title="Virtual rehearsal result" />
        <section className="panel p-5 max-w-4xl grid gap-4">
          <IconButton label="Back to register" click={saved}>
            <ArrowLeft size={18} />
          </IconButton>
          <p role="status" className="font-semibold">
            {receipt.result.passed ? "Fixture passed" : "Fixture failed"} —
            draft evidence recorded
          </p>
          <p className="text-sm">
            Synthetic protocol decisions only. This result does not authorize or
            control equipment.
          </p>
          <div className="overflow-x-auto">
            <table className="w-full text-sm text-left">
              <thead>
                <tr className="border-b border-line">
                  {[
                    "Virtual tick",
                    "Event",
                    "Actor",
                    "Expected decision",
                    "Actual decision",
                  ].map((x) => (
                    <th key={x} scope="col" className="p-2">
                      {x}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {receipt.result.steps.map((s) => (
                  <tr key={s.tick} className="border-b border-line">
                    <td className="p-2">{s.tick}</td>
                    <td className="p-2">{s.event}</td>
                    <td className="p-2">{s.actor}</td>
                    <td className="p-2">{s.expected}</td>
                    <td className="p-2">{s.actual}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div>
            <Link className="btn" href="/validation-evidence">
              Open validation evidence
            </Link>
          </div>
        </section>
      </>
    );
  return (
    <>
      <PageHeader title="Run virtual rehearsal" />
      <form className="panel p-5 max-w-4xl grid gap-4" onSubmit={run}>
        <p className="font-medium">{project.name}</p>
        <p className="text-sm">
          Run a fixed software-only exercise using synthetic events. No
          equipment or remote controller is connected.
        </p>
        {error && <ErrorState error={error} />}
        <fieldset disabled={busy} className="grid gap-4 md:grid-cols-2">
          <Field label="Evidence code">
            <input
              required
              maxLength={64}
              pattern="[A-Za-z0-9_.\-]+"
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
          </Field>
          <Field label="Evidence name">
            <input
              required
              maxLength={200}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </Field>
          <Field label="Scenario">
            <select
              aria-label="Scenario"
              value={scenario}
              onChange={(e) => setScenario(e.target.value)}
            >
              {scenarios.map(([id, label]) => (
                <option key={id} value={id}>
                  {label}
                </option>
              ))}
            </select>
          </Field>
        </fieldset>
        <FormActions busy={busy} close={close} label="Run and store draft" />
      </form>
    </>
  );
}
