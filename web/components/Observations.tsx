"use client";
import { useState } from "react";
import { Eye, Download } from "lucide-react";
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
function RecordingDownload({
  row,
  close,
}: {
  row: Observation;
  close: () => void;
}) {
  const [from, setFrom] = useState(() => localTime(row.observedAt, -60));
  const [to, setTo] = useState(() => localTime(row.observedAt, 60));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function download() {
    const start = new Date(from);
    const end = new Date(to);
    if (
      !Number.isFinite(start.valueOf()) ||
      !Number.isFinite(end.valueOf()) ||
      end <= start ||
      end.valueOf() - start.valueOf() > 24 * 60 * 60 * 1000
    ) {
      setError("Select a valid time range of up to 24 hours.");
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
      const data = await api<unknown>(
        "observations/recording?" + query.toString(),
      );
      const url = URL.createObjectURL(
        new Blob([JSON.stringify(data, null, 2)], { type: "application/json" }),
      );
      const a = document.createElement("a");
      a.href = url;
      a.download = "axonforge-recording-" + row.channelId + ".json";
      a.click();
      URL.revokeObjectURL(url);
      close();
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  }
  return (
    <Modal title="Download recording" close={close} busy={busy}>
      <form
        className="grid gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          void download();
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
          Times use {Intl.DateTimeFormat().resolvedOptions().timeZone}. Maximum
          1,000 observations in a 24-hour window. Recorded data is not live
          telemetry.
        </p>
        {error && <ErrorState error={error} />}
        <FormActions close={close} busy={busy} label="Download" />
      </form>
    </Modal>
  );
}
export default function Observations() {
  const [row, setRow] = useState<Observation | null>(null);
  const [recording, setRecording] = useState<Observation | null>(null);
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
              click={() => setRecording(x)}
            >
              <Download size={16} />
            </IconButton>
          </>
        )}
      />
      {recording && (
        <RecordingDownload row={recording} close={() => setRecording(null)} />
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
