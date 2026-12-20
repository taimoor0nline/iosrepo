"use client";
import { useState, type FormEvent } from "react";
import { api } from "../lib/api";
import { dayBoundary } from "../lib/query";
import { Details, ErrorState, Field } from "./Ui";

type Usage = {
  from: string;
  toExclusive: string;
  fixtureCaptures: number;
  fixtureSamples: number;
  measuredCaptures: number;
  measuredSamples: number;
  meaning: string;
};
export default function CaptureUsage() {
  const [from, setFrom] = useState(""),
    [to, setTo] = useState(""),
    [result, setResult] = useState<Usage | null>(null),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  async function submit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setError("");
    setResult(null);
    if (!from || !to || from > to) {
      setError("Select a valid date range.");
      return;
    }
    setBusy(true);
    try {
      const q = new URLSearchParams({
        from: dayBoundary(from),
        toExclusive: dayBoundary(to, true),
      });
      setResult(await api<Usage>("workspace/capture-usage?" + q));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <section className="panel p-5 max-w-3xl grid gap-3">
      <h2 className="font-semibold">Local simulation capture usage</h2>
      <form
        className="grid sm:grid-cols-[1fr_1fr_auto] gap-3 items-end"
        onSubmit={submit}
      >
        <Field label="From date">
          <input
            type="date"
            required
            value={from}
            onChange={(e) => {
              setFrom(e.target.value);
              setResult(null);
            }}
          />
        </Field>
        <Field label="To date">
          <input
            type="date"
            required
            value={to}
            onChange={(e) => {
              setTo(e.target.value);
              setResult(null);
            }}
          />
        </Field>
        <button className="btn" type="submit" disabled={busy}>
          {busy ? "Loading…" : "View usage"}
        </button>
      </form>
      {error && <ErrorState error={error} />}
      {result && (
        <Details
          values={[
            ["Fixture captures", result.fixtureCaptures.toLocaleString()],
            [
              "Fixture observations included",
              result.fixtureSamples.toLocaleString(),
            ],
            ["Measured captures", result.measuredCaptures.toLocaleString()],
            [
              "Measured observations included",
              result.measuredSamples.toLocaleString(),
            ],
          ]}
        />
      )}
      <p className="text-sm text-muted">
        Counts server-generated exports in a range of up to 31 days. Repeated
        export requests count separately. This is local usage evidence, not a
        bill or a CorePlatform usage submission.
      </p>
    </section>
  );
}
