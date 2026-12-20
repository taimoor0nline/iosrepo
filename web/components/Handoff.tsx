"use client";
import { useEffect, useState } from "react";
import { Field, ErrorState } from "./Ui";
import { api } from "../lib/api";
import { MutationForm } from "./Forms";
export function AssetHandoffDialog({
  id,
  code,
  close,
}: {
  id: string;
  code: string;
  close: () => void;
}) {
  async function download() {
    const data = await api<{
      schemaVersion: number;
      packageKind: string;
      asset: { id: string };
    }>("integrations/handoff/assets/" + id);
    if (
      data.schemaVersion !== 1 ||
      data.packageKind !== "asset-engineering-handoff" ||
      data.asset.id !== id
    )
      throw Error("Invalid handoff package.");
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(data, null, 2)], { type: "application/json" }),
    );
    const a = document.createElement("a");
    a.href = url;
    a.download = "axonforge-handoff-" + id + ".json";
    a.click();
    URL.revokeObjectURL(url);
    close();
  }
  return (
    <MutationForm
      title={"Export asset handoff — " + code}
      label="Download JSON"
      close={close}
      save={download}
    >
      <p>
        Export approved equipment profiles, observation channel definitions and
        active external references for this asset. The package contains no
        credentials or machine commands. Export telemetry history separately
        when needed.
      </p>
    </MutationForm>
  );
}

type Channel = {
  id: string;
  code: string;
  name: string;
  unit: string;
  sourceKind: string;
};
export function CaptureHandoffDialog({
  id,
  code,
  close,
}: {
  id: string;
  code: string;
  close: () => void;
}) {
  const [channels, setChannels] = useState<Channel[]>([]),
    [channel, setChannel] = useState(""),
    [from, setFrom] = useState(""),
    [to, setTo] = useState("");
  const [loading, setLoading] = useState(true),
    [error, setError] = useState("");
  useEffect(() => {
    const c = new AbortController();
    api<{ channels: Channel[] }>(
      "integrations/handoff/assets/" + id,
      "GET",
      undefined,
      c.signal,
    )
      .then((x) => setChannels(x.channels))
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      })
      .finally(() => {
        if (!c.signal.aborted) setLoading(false);
      });
    return () => c.abort();
  }, [id]);
  async function download() {
    const start = new Date(from),
      end = new Date(to);
    if (
      !channel ||
      !Number.isFinite(start.valueOf()) ||
      !Number.isFinite(end.valueOf()) ||
      end <= start ||
      end.valueOf() - start.valueOf() > 7 * 86400000
    )
      throw Error("Select a channel and valid time range of up to seven days.");
    const q = new URLSearchParams({
      channelId: channel,
      observedFrom: start.toISOString(),
      observedToExclusive: end.toISOString(),
    });
    const data = await api<{
      schemaVersion: number;
      packageKind: string;
      assetHandoff: { asset: { id: string } };
      telemetry: { channelId: string; entries: unknown[] };
    }>("integrations/handoff/assets/" + id + "/capture?" + q);
    if (
      data.schemaVersion !== 1 ||
      data.packageKind !== "offline-simulation-capture" ||
      data.assetHandoff.asset.id !== id ||
      data.telemetry.channelId !== channel ||
      !Array.isArray(data.telemetry.entries) ||
      data.telemetry.entries.length < 1 ||
      data.telemetry.entries.length > 10000
    )
      throw Error("Invalid simulation capture response.");
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(data, null, 2)], { type: "application/json" }),
    );
    const a = document.createElement("a");
    a.href = url;
    a.download = "axonforge-simulation-capture-" + id + ".json";
    a.click();
    URL.revokeObjectURL(url);
    close();
  }
  return (
    <MutationForm
      title={"Export simulation capture — " + code}
      label="Download capture"
      close={close}
      save={download}
    >
      <p className="text-sm">
        Package approved asset metadata and recorded observations for offline
        simulation or analysis. This does not launch a simulation or certify
        equipment. Limit 10,000 samples in seven days.
      </p>
      {loading && <p role="status">Loading approved channels…</p>}
      {error && <ErrorState error={error} />}
      {!loading && !error && channels.length === 0 && (
        <p>No approved observation channels are available.</p>
      )}
      <Field label="Approved observation channel">
        <select
          required
          value={channel}
          onChange={(e) => setChannel(e.target.value)}
        >
          <option value="">Select</option>
          {channels.map((x) => (
            <option key={x.id} value={x.id}>
              {x.code} — {x.name} ({x.unit}, {x.sourceKind})
            </option>
          ))}
        </select>
      </Field>
      <Field label="Observed from">
        <input
          required
          type="datetime-local"
          value={from}
          onChange={(e) => setFrom(e.target.value)}
        />
      </Field>
      <Field label="Observed to (exclusive)">
        <input
          required
          type="datetime-local"
          value={to}
          onChange={(e) => setTo(e.target.value)}
        />
      </Field>
      <p className="text-xs text-muted">
        Times use {Intl.DateTimeFormat().resolvedOptions().timeZone}.
      </p>
    </MutationForm>
  );
}
