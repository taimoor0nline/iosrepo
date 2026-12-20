"use client";
import { useState, useRef, useEffect, useCallback } from "react";
import { Eye, Download, Play, Pause, ChartNoAxesCombined } from "lucide-react";
import TelemetryTrend from "./TelemetryTrend";
import { playbackIndex, playbackTime } from "../lib/recording-playback";
import { api } from "../lib/api";
import { DataTable, timestamp, type Column } from "./DataTable";
import {
  Details,
  ErrorState,
  Field,
  FormActions,
  IconButton,
  Modal,
  PageHeader,
} from "./Ui";

type Observation = {
  id: string;
  channelId: string;
  channelCode: string;
  approvedRevision: string;
  assetId: string;
  gatewayId: string;
  siteId: string;
  protocol: string;
  sourceKind: string;
  unit: string;
  generation: number;
  sequence: number;
  observedAt: string;
  receivedAt: string;
  value: number;
  quality: string;
};
type Recording = {
  schemaVersion: number;
  recordingKind: string;
  channelId: string;
  observedFrom: string;
  observedToExclusive: string;
  capturedAt: string;
  entries: { offsetMilliseconds: number; observation: Observation }[];
};
function RecordingPlayer({ recording }: { recording: Recording }) {
  const entries = recording.entries;
  const duration = entries.at(-1)?.offsetMilliseconds ?? 0;
  const [elapsed, setElapsed] = useState(0),
    [position, setPosition] = useState(0),
    [speed, setSpeed] = useState(1),
    [playing, setPlaying] = useState(false);
  const timer = useRef<ReturnType<typeof setInterval> | null>(null);
  const pause = useCallback(() => {
    if (timer.current !== null) clearInterval(timer.current);
    timer.current = null;
    setPlaying(false);
  }, []);
  useEffect(() => {
    const visibility = () => {
      if (document.visibilityState !== "visible") pause();
    };
    document.addEventListener("visibilitychange", visibility);
    return () => {
      document.removeEventListener("visibilitychange", visibility);
      if (timer.current !== null) clearInterval(timer.current);
      timer.current = null;
    };
  }, [pause]);
  function play() {
    if (timer.current !== null || duration <= 0) return;
    const origin = elapsed >= duration ? 0 : elapsed,
      started = performance.now();
    setElapsed(origin);
    setPosition(Math.max(0, playbackIndex(entries, origin)));
    setPlaying(true);
    timer.current = setInterval(() => {
      const next = playbackTime(
        origin,
        performance.now() - started,
        speed,
        duration,
      );
      setElapsed(next);
      setPosition(Math.max(0, playbackIndex(entries, next)));
      if (next >= duration) pause();
    }, 50);
  }
  function scrub(index: number) {
    pause();
    setPosition(index);
    setElapsed(entries[index].offsetMilliseconds);
  }
  const sample = entries[position];
  if (!sample)
    return (
      <p role="status">No recorded observations in the selected interval.</p>
    );
  const row = sample.observation;
  return (
    <div className="grid gap-4">
      <p className="text-sm font-medium">
        Historical playback · recorded telemetry, not live or simulated machine
        output.
      </p>
      <div className="grid gap-2">
        <Field label="Replay sample">
          <input
            type="range"
            min={0}
            max={entries.length - 1}
            value={position}
            onChange={(e) => scrub(Number(e.target.value))}
          />
        </Field>
        <p className="text-xs text-muted">
          Sample {position + 1} of {entries.length} · elapsed{" "}
          {Math.floor(elapsed)} / {duration} ms
        </p>
        <div className="flex gap-2 items-end flex-wrap">
          <Field label="Playback speed">
            <select
              value={speed}
              disabled={playing}
              onChange={(e) => setSpeed(Number(e.target.value))}
            >
              <option value={1}>1×</option>
              <option value={10}>10×</option>
              <option value={60}>60×</option>
            </select>
          </Field>
          {playing ? (
            <button className="btn" type="button" onClick={pause}>
              <Pause size={16} /> Pause
            </button>
          ) : (
            <button
              className="btn btn-primary"
              type="button"
              disabled={duration <= 0}
              onClick={play}
            >
              <Play size={16} /> Play recording
            </button>
          )}
        </div>
      </div>
      <div className="panel p-4 grid gap-3">
        <p className="text-xs text-muted">Recorded value</p>
        <p className="text-2xl font-semibold" aria-label="Recorded value">
          {row.value} {row.unit}
        </p>
        <Details
          values={[
            ["Channel", row.channelCode],
            ["Provenance", row.sourceKind],
            ["Quality", row.quality],
            ["Observed at", row.observedAt],
            ["Received at", row.receivedAt],
            ["Approved revision", row.approvedRevision],
            ["Device sequence", String(row.sequence)],
            ["Recording capture", recording.capturedAt],
          ]}
        />
      </div>
      <p className="text-xs text-muted">
        Playback selects existing samples at their recorded offsets. No samples
        are interpolated or sent to the ingestion API.
      </p>
    </div>
  );
}
const columns: Column<Observation>[] = [
  {
    key: "observedAt",
    label: "Observed at",
    sort: true,
    cell: (x) => timestamp(x.observedAt),
  },
  {
    key: "channelCode",
    label: "Channel",
    sort: true,
    cell: (x) => x.channelCode,
  },
  { key: "value", label: "Value", sort: true, cell: (x) => String(x.value) },
  { key: "unit", label: "Unit", cell: (x) => x.unit },
  { key: "quality", label: "Quality", sort: true, cell: (x) => x.quality },
  { key: "sourceKind", label: "Provenance", cell: (x) => x.sourceKind },
  {
    key: "receivedAt",
    label: "Received at",
    sort: true,
    cell: (x) => timestamp(x.receivedAt),
  },
  { key: "protocol", label: "Protocol", cell: (x) => x.protocol },
];
function localTime(utc: string, deltaSeconds: number): string {
  const date = new Date(new Date(utc).getTime() + deltaSeconds * 1000);
  return new Date(date.getTime() - date.getTimezoneOffset() * 60000)
    .toISOString()
    .slice(0, 19);
}
function RecordingDialog({
  row,
  close,
  mode,
}: {
  row: Observation;
  close: () => void;
  mode: "download" | "replay" | "export";
}) {
  const [from, setFrom] = useState(() => localTime(row.observedAt, -60));
  const [to, setTo] = useState(() => localTime(row.observedAt, 60));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [replay, setReplay] = useState<Recording | null>(null);
  async function retrieve() {
    const start = new Date(from);
    const end = new Date(to);
    if (
      !Number.isFinite(start.valueOf()) ||
      !Number.isFinite(end.valueOf()) ||
      end <= start ||
      end.valueOf() - start.valueOf() >
        (mode === "export" ? 168 : 24) * 60 * 60 * 1000
    ) {
      setError(
        "Select a valid time range of up to " +
          (mode === "export" ? "7 days." : "24 hours."),
      );
      return;
    }
    setBusy(true);
    setError("");
    try {
      const query = new URLSearchParams({
        channelId: row.channelId,
        observedFrom: start.toISOString(),
        observedToExclusive: end.toISOString(),
      });
      const data = await api<Recording>(
        "observations/" +
          (mode === "export" ? "export" : "recording") +
          "?" +
          query.toString(),
      );
      if (
        data.schemaVersion !== 1 ||
        data.recordingKind !==
          (mode === "export"
            ? "recorded-telemetry-export"
            : "recorded-telemetry") ||
        data.channelId !== row.channelId ||
        !Array.isArray(data.entries) ||
        data.entries.length > (mode === "export" ? 10000 : 1000)
      )
        throw Error("Unsupported recording response.");
      if (mode === "replay") {
        setReplay(data);
        setBusy(false);
        return;
      }
      const url = URL.createObjectURL(
        new Blob([JSON.stringify(data, null, 2)], { type: "application/json" }),
      );
      const a = document.createElement("a");
      a.href = url;
      a.download =
        "axonforge-" +
        (mode === "export" ? "export-" : "recording-") +
        row.channelId +
        ".json";
      a.click();
      URL.revokeObjectURL(url);
      close();
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  }
  return (
    <Modal
      title={
        mode === "export"
          ? "Export telemetry"
          : mode === "download"
            ? "Download recording"
            : "Replay recording"
      }
      close={close}
      busy={busy}
    >
      {replay ? (
        <RecordingPlayer recording={replay} />
      ) : (
        <form
          className="grid gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            void retrieve();
          }}
        >
          <Details
            values={[
              ["Channel", row.channelCode],
              ["Provenance", row.sourceKind],
            ]}
          />
          <Field label="Observed from">
            <input
              type="datetime-local"
              required
              step={1}
              value={from}
              onChange={(e) => setFrom(e.target.value)}
            />
          </Field>
          <Field label="Observed to (exclusive)">
            <input
              type="datetime-local"
              required
              step={1}
              value={to}
              onChange={(e) => setTo(e.target.value)}
            />
          </Field>
          <p className="text-xs text-muted">
            Times use {Intl.DateTimeFormat().resolvedOptions().timeZone}.
            {mode === "export"
              ? "Maximum 10,000 observations in a 7-day window."
              : "Maximum 1,000 observations in a 24-hour window."}{" "}
            Recorded data is not live telemetry.
          </p>
          {error && <ErrorState error={error} />}
          <FormActions
            close={close}
            busy={busy}
            label={mode !== "replay" ? "Download" : "Load recording"}
          />
        </form>
      )}
    </Modal>
  );
}
export default function Observations() {
  const [row, setRow] = useState<Observation | null>(null);
  const [trend, setTrend] = useState<Observation | null>(null);
  const [recording, setRecording] = useState<{
    row: Observation;
    mode: "download" | "replay" | "export";
  } | null>(null);
  if (trend) return <TelemetryTrend row={trend} close={() => setTrend(null)} />;
  return (
    <>
      <PageHeader title="Telemetry history" />
      <DataTable
        endpoint="observations"
        columns={columns}
        sort="observedAt"
        mode="observations"
        actorNames={false}
        statuses={["good", "uncertain", "bad"]}
        actions={(x) => (
          <>
            <IconButton
              label={"View observation " + x.channelCode + " " + x.sequence}
              click={() => setRow(x)}
            >
              <Eye size={16} />
            </IconButton>
            <IconButton
              label={"Download recording " + x.channelCode + " " + x.sequence}
              click={() => setRecording({ row: x, mode: "download" })}
            >
              <Download size={16} />
            </IconButton>
            <IconButton
              label={"Export telemetry " + x.channelCode + " " + x.sequence}
              click={() => setRecording({ row: x, mode: "export" })}
            >
              <Download size={16} />
            </IconButton>
            <IconButton
              label={"View trends " + x.channelCode + " " + x.sequence}
              click={() => setTrend(x)}
            >
              <ChartNoAxesCombined size={16} />
            </IconButton>
            <IconButton
              label={"Replay recording " + x.channelCode + " " + x.sequence}
              click={() => setRecording({ row: x, mode: "replay" })}
            >
              <Play size={16} />
            </IconButton>
          </>
        )}
      />
      {recording && (
        <RecordingDialog
          row={recording.row}
          mode={recording.mode}
          close={() => setRecording(null)}
        />
      )}
      {row && (
        <Modal
          title={"Observation: " + row.channelCode}
          close={() => setRow(null)}
        >
          <Details
            values={[
              ["Observed at", row.observedAt],
              ["Received at", row.receivedAt],
              ["Value", String(row.value) + " " + row.unit],
              ["Quality", row.quality],
              ["Provenance", row.sourceKind],
              ["Protocol", row.protocol],
              ["Channel ID", row.channelId],
              ["Approved revision", row.approvedRevision],
              ["Asset", row.assetId],
              ["Gateway", row.gatewayId],
              ["Site", row.siteId],
              ["Generation", String(row.generation)],
              ["Sequence", String(row.sequence)],
            ]}
          />
        </Modal>
      )}
    </>
  );
}
