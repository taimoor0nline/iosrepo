"use client";
import { useState, type FormEvent } from "react";
import { Download, ArrowLeft } from "lucide-react";
import { api } from "../lib/api";
import {
  Details,
  ErrorState,
  Field,
  FormActions,
  IconButton,
  PageHeader,
} from "./Ui";
import { timestamp } from "./DataTable";
type Bucket = {
  from: string;
  toExclusive: string;
  good: number;
  uncertain: number;
  bad: number;
  minimum: number | null;
  mean: number | null;
  maximum: number | null;
};
type Series = {
  approvedRevision: string;
  sourceKind: string;
  unit: string;
  generation: number;
  buckets: Bucket[];
};
type Report = {
  schemaVersion: number;
  channelId: string;
  observedFrom: string;
  observedToExclusive: string;
  capturedAt: string;
  bucketMinutes: number;
  sampleCount: number;
  series: Series[];
};
function toLocal(iso: string, minutes: number) {
  const d = new Date(new Date(iso).valueOf() + minutes * 60000);
  return new Date(d.valueOf() - d.getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 16);
}
function number(n: number | null) {
  return n === null
    ? "—"
    : n.toLocaleString(undefined, { maximumSignificantDigits: 6 });
}
function Graph({ report, series }: { report: Report; series: Series }) {
  const points = series.buckets.filter((b) => b.mean !== null);
  if (!points.length)
    return <p role="status">No good-quality values in this series.</p>;
  const scale =
    points.reduce(
      (s, b) => Math.max(s, Math.abs(b.minimum!), Math.abs(b.maximum!)),
      0,
    ) || 1;
  const lo = Math.min(...points.map((b) => b.minimum! / scale)),
    hi = Math.max(...points.map((b) => b.maximum! / scale));
  const y = (v: number) =>
    hi === lo ? 120 : 220 - ((v / scale - lo) / (hi - lo)) * 200;
  const start = new Date(report.observedFrom).valueOf(),
    span = new Date(report.observedToExclusive).valueOf() - start;
  const x = (b: Bucket) =>
    40 + ((new Date(b.from).valueOf() - start) / span) * 620;
  return (
    <figure className="grid gap-2">
      <svg
        viewBox="0 0 700 260"
        role="img"
        aria-label={
          "Good-quality " +
          series.sourceKind +
          " mean points and minimum to maximum ranges in " +
          series.unit
        }
        className="w-full h-auto text-slate-700"
      >
        <path
          d="M40 20V220H660"
          stroke="currentColor"
          strokeWidth="1"
          fill="none"
        />
        {points.map((b) => (
          <g key={b.from}>
            <line
              x1={x(b)}
              x2={x(b)}
              y1={y(b.minimum!)}
              y2={y(b.maximum!)}
              stroke="#2563eb"
              strokeWidth="2"
            />
            <circle cx={x(b)} cy={y(b.mean!)} r="3" fill="#2563eb">
              <title>
                {timestamp(b.from)}: {number(b.mean)} {series.unit}
              </title>
            </circle>
          </g>
        ))}
      </svg>
      <div className="flex flex-wrap justify-between gap-2 text-xs text-muted">
        <span>Start: {timestamp(report.observedFrom)}</span>
        <span>End: {timestamp(report.observedToExclusive)}</span>
      </div>
      <figcaption className="text-xs text-muted">
        Points are good-quality bucket means; vertical bars show observed
        ranges. No interpolation or values for empty intervals.
      </figcaption>
    </figure>
  );
}
export default function TelemetryTrend({
  row,
  close,
}: {
  row: { channelId: string; channelCode: string; observedAt: string };
  close: () => void;
}) {
  const [from, setFrom] = useState(() => toLocal(row.observedAt, -60)),
    [to, setTo] = useState(() => toLocal(row.observedAt, 60)),
    [minutes, setMinutes] = useState("15");
  const [report, setReport] = useState<Report | null>(null),
    [seriesIndex, setSeriesIndex] = useState(0),
    [bucketIndex, setBucketIndex] = useState(0),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  async function load(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setError("");
    setReport(null);
    const start = new Date(from),
      end = new Date(to);
    if (
      !Number.isFinite(start.valueOf()) ||
      !Number.isFinite(end.valueOf()) ||
      end <= start ||
      end.valueOf() - start.valueOf() > 7 * 86400000
    ) {
      setError("Select a nonempty interval of at most seven days.");
      return;
    }
    setBusy(true);
    try {
      const query = new URLSearchParams({
        channelId: row.channelId,
        observedFrom: start.toISOString(),
        observedToExclusive: end.toISOString(),
        bucketMinutes: minutes,
      });
      const result = await api<Report>(
        "observations/trend?" + query.toString(),
      );
      if (result.schemaVersion !== 1 || result.channelId !== row.channelId)
        throw Error("Unexpected report response.");
      setReport(result);
      setSeriesIndex(0);
      setBucketIndex(0);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  function download() {
    if (!report) return;
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(report, null, 2)], { type: "application/json" }),
    );
    const a = document.createElement("a");
    a.href = url;
    a.download = "axonforge-trend-" + row.channelId + ".json";
    a.click();
    URL.revokeObjectURL(url);
  }
  const series = report?.series[seriesIndex],
    bucket = series?.buckets[bucketIndex];
  return (
    <>
      <PageHeader title={"Telemetry trends — " + row.channelCode} />
      <div className="panel p-5 grid gap-4">
        <IconButton label="Back to telemetry" click={close}>
          <ArrowLeft size={16} />
        </IconButton>
        <form onSubmit={load} className="grid gap-4">
          <fieldset
            disabled={busy}
            className="grid grid-cols-1 md:grid-cols-3 gap-3"
          >
            <Field label="Observed from">
              <input
                type="datetime-local"
                required
                value={from}
                onChange={(e) => setFrom(e.target.value)}
              />
            </Field>
            <Field label="Observed to (exclusive)">
              <input
                type="datetime-local"
                required
                value={to}
                onChange={(e) => setTo(e.target.value)}
              />
            </Field>
            <Field label="Bucket interval">
              <select
                value={minutes}
                onChange={(e) => setMinutes(e.target.value)}
              >
                <option value="5">5 minutes</option>
                <option value="15">15 minutes</option>
                <option value="60">60 minutes</option>
              </select>
            </Field>
          </fieldset>
          <p className="text-xs text-muted">
            Maximum seven days and 10,000 observations. Times use{" "}
            {Intl.DateTimeFormat().resolvedOptions().timeZone}.
          </p>
          {error && <ErrorState error={error} />}
          <FormActions close={close} busy={busy} label="Generate report" />
        </form>
        {report && (
          <section className="grid gap-4 border-t border-line pt-4">
            <div className="flex items-center justify-between gap-3">
              <h2 className="font-semibold">
                Recorded observations: {report.sampleCount}
              </h2>
              <IconButton label="Download trend report" click={download}>
                <Download size={16} />
              </IconButton>
            </div>
            {!series ? (
              <p role="status">No observations in the selected range.</p>
            ) : (
              <>
                <Field label="Source, unit, approved revision and generation">
                  <select
                    value={seriesIndex}
                    onChange={(e) => {
                      setSeriesIndex(Number(e.target.value));
                      setBucketIndex(0);
                    }}
                  >
                    {report.series.map((s, i) => (
                      <option key={i} value={i}>
                        {s.sourceKind} · {s.unit} · {s.approvedRevision} ·
                        generation {s.generation}
                      </option>
                    ))}
                  </select>
                </Field>
                <Graph report={report} series={series} />
                <Field label="Inspect recorded interval">
                  <select
                    value={bucketIndex}
                    onChange={(e) => setBucketIndex(Number(e.target.value))}
                  >
                    {series.buckets.map((b, i) => (
                      <option key={b.from} value={i}>
                        {timestamp(b.from)} – {timestamp(b.toExclusive)}
                      </option>
                    ))}
                  </select>
                </Field>
                {bucket && (
                  <Details
                    values={[
                      ["Minimum", number(bucket.minimum) + " " + series.unit],
                      ["Mean", number(bucket.mean) + " " + series.unit],
                      ["Maximum", number(bucket.maximum) + " " + series.unit],
                      ["Good samples", String(bucket.good)],
                      ["Uncertain samples", String(bucket.uncertain)],
                      ["Bad samples", String(bucket.bad)],
                    ]}
                  />
                )}
              </>
            )}
          </section>
        )}
      </div>
    </>
  );
}
