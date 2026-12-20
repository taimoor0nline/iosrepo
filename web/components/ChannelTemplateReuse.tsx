"use client";
import { useState, type FormEvent } from "react";
import { api } from "../lib/api";
import { Details, ErrorState, Field, FormActions, PageHeader } from "./Ui";
import { Lookup } from "./Workspace";

type Source = {
  id: string;
  version: string;
  code: string;
  protocol: string;
  unit: string;
  sourceKind: string;
  minIntervalSeconds: number;
};
export default function ChannelTemplateReuse({
  source,
  close,
  saved,
}: {
  source: Source;
  close: () => void;
  saved: () => void;
}) {
  const [form, setForm] = useState({
      sourceProfileId: "",
      targetProfileId: "",
      gatewayId: "",
      code: "",
      name: "",
      sourceRef: "",
      compatibilityReference: "",
    }),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  function change<K extends keyof typeof form>(key: K, value: string) {
    setForm((f) => ({ ...f, [key]: value }));
  }
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await api("channels/" + source.id + "/reuse", "POST", {
        version: source.version,
        ...form,
      });
      saved();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <PageHeader title={"Reuse approved mapping — " + source.code} />
      <form className="panel p-5 max-w-4xl grid gap-4" onSubmit={submit}>
        <Details
          values={[
            ["Protocol", source.protocol],
            ["Unit", source.unit],
            ["Provenance", source.sourceKind],
            ["Minimum interval", source.minIntervalSeconds + " seconds"],
          ]}
        />
        <p className="text-sm">
          Select approved source and target profiles for matching equipment
          models. Supply the target gateway&apos;s reviewed signal reference. Only a
          new draft mapping is created; approval and device data are not copied.
        </p>
        <fieldset className="grid md:grid-cols-2 gap-4" disabled={busy}>
          <Lookup
            endpoint="equipment-profiles"
            label="Source equipment profile"
            value={form.sourceProfileId}
            change={(v) => change("sourceProfileId", v)}
            status="approved"
          />
          <Lookup
            endpoint="equipment-profiles"
            label="Target equipment profile"
            value={form.targetProfileId}
            change={(v) => change("targetProfileId", v)}
            status="approved"
          />
          <Lookup
            endpoint="edge-management"
            label="Target gateway"
            value={form.gatewayId}
            change={(v) => change("gatewayId", v)}
          />
          <Field label="Target code">
            <input
              required
              maxLength={64}
              value={form.code}
              onChange={(e) => change("code", e.target.value)}
            />
          </Field>
          <Field label="Target name">
            <input
              required
              maxLength={200}
              value={form.name}
              onChange={(e) => change("name", e.target.value)}
            />
          </Field>
          <Field label="Target gateway signal">
            <input
              required
              maxLength={120}
              pattern="[A-Za-z0-9_.-]+"
              value={form.sourceRef}
              onChange={(e) => change("sourceRef", e.target.value)}
            />
          </Field>
          <Field label="Compatibility review reference">
            <input
              required
              maxLength={120}
              value={form.compatibilityReference}
              onChange={(e) => change("compatibilityReference", e.target.value)}
            />
          </Field>
        </fieldset>
        {error && <ErrorState error={error} />}
        <FormActions
          close={() => {
            if (window.confirm("Discard this draft?")) close();
          }}
          busy={busy}
          label="Create draft"
        />
      </form>
    </>
  );
}
