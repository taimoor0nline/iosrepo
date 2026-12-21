"use client";
import { useState, type FormEvent } from "react";
import { Plus, Trash2 } from "lucide-react";
import { Field, ErrorState, FormActions, IconButton, PageHeader } from "./Ui";
import {
  fieldTypes,
  readOemFile,
  validateOem,
  type OemData,
  type OemField,
  type OemSignal,
} from "../lib/oem";

function Definition({
  entry,
  label,
  update,
  remove,
  children,
}: {
  entry: OemSignal | OemField;
  label: string;
  update: (change: { key?: string; label?: string; unit?: string }) => void;
  remove: () => void;
  children: React.ReactNode;
}) {
  return (
    <fieldset className="grid min-w-0 gap-3 rounded-md border border-line px-4 pb-4 sm:grid-cols-2 md:grid-cols-3">
      <legend className="font-medium">
        <span className="inline-flex items-center gap-2">
          {label}
          <IconButton label={"Remove " + label.toLowerCase()} click={remove}>
            <Trash2 size={16} />
          </IconButton>
        </span>
      </legend>
      <Field label="Key">
        <input
          required
          maxLength={64}
          value={entry.key}
          onChange={(e) => update({ key: e.target.value })}
        />
      </Field>
      <Field label="Label">
        <input
          required
          dir="auto"
          maxLength={120}
          value={entry.label}
          onChange={(e) => update({ label: e.target.value })}
        />
      </Field>
      <Field label={"protocol" in entry ? "Unit" : "Unit (optional)"}>
        <input
          required={"protocol" in entry}
          dir="auto"
          maxLength={32}
          value={entry.unit ?? ""}
          onChange={(e) => update({ unit: e.target.value })}
        />
      </Field>
      {children}
    </fieldset>
  );
}

export default function OemEditor({
  context,
  initial,
  close,
  save,
}: {
  context: string;
  initial: OemData | null;
  close: () => void;
  save: (reference: string, data: OemData) => Promise<void>;
}) {
  const [parameters, setParameters] = useState(initial?.parameters ?? []);
  const [signals, setSignals] = useState(initial?.signals ?? []);
  const [reference, setReference] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [dirty, setDirty] = useState(false);
  function cancel() {
    if (!dirty || window.confirm("Discard unsaved changes?")) close();
  }
  async function importFile(file: File) {
    setBusy(true);
    setError("");
    try {
      if (file.size > 256 * 1024)
        throw Error("Choose a JSON file of up to 256 KiB.");
      const data = readOemFile(
        new TextDecoder("utf-8", { fatal: true }).decode(
          await file.arrayBuffer(),
        ),
      );
      if (
        (parameters.length || signals.length) &&
        !window.confirm(
          "Replace this form’s parameters and signals with the imported values?",
        )
      )
        return;
      setParameters(data.parameters);
      setSignals(data.signals);
      setDirty(true);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      const data = {
        parameters: parameters.map((p) => ({
          ...p,
          unit: p.unit?.trim() || null,
        })),
        signals,
      };
      validateOem(data);
      await save(reference.trim(), data);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <PageHeader title="OEM configuration draft" />
      <form
        className="panel grid min-w-0 max-w-5xl gap-4 p-4 md:p-5 [overflow-wrap:anywhere]"
        onChange={() => setDirty(true)}
        onSubmit={submit}
      >
        <p className="font-semibold">{context}</p>
        <p>
          Record read-only equipment settings. Keep passwords, tokens and
          connection secrets outside this register.
        </p>
        <fieldset disabled={busy} className="grid min-w-0 gap-4">
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Change reference">
              <input
                required
                maxLength={120}
                value={reference}
                onChange={(e) => setReference(e.target.value)}
              />
            </Field>
            <Field label="Import JSON (optional)">
              <input
                type="file"
                accept=".json,application/json"
                onChange={(e) => {
                  const file = e.target.files?.[0];
                  e.target.value = "";
                  if (file) void importFile(file);
                }}
              />
            </Field>
          </div>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="font-semibold">Parameters ({parameters.length})</h2>
            <button
              type="button"
              className="btn"
              disabled={parameters.length >= 128}
              onClick={() => {
                setDirty(true);
                setParameters([
                  ...parameters,
                  { key: "", label: "", unit: "", type: "text", value: "" },
                ]);
              }}
            >
              <Plus size={16} />
              Add parameter
            </button>
          </div>
          {parameters.map((p, i) => {
            function update(change: Partial<OemField>) {
              setParameters(
                parameters.map((item, n) =>
                  n === i ? { ...item, ...change } : item,
                ),
              );
            }
            return (
              <Definition
                key={i}
                entry={p}
                label={"Parameter " + (i + 1)}
                update={update}
                remove={() => {
                  setDirty(true);
                  setParameters(parameters.filter((_, n) => n !== i));
                }}
              >
                <Field label="Value type">
                  <select
                    value={p.type}
                    onChange={(e) =>
                      update({ type: e.target.value as OemField["type"] })
                    }
                  >
                    {fieldTypes.map((type) => (
                      <option key={type} value={type}>
                        {type === "json"
                          ? "JSON"
                          : type[0].toUpperCase() + type.slice(1)}
                      </option>
                    ))}
                  </select>
                </Field>
                <div className="md:col-span-2">
                  <Field label={p.type === "json" ? "Value (JSON)" : "Value"}>
                    {p.type === "boolean" ? (
                      <select
                        required
                        value={
                          ["true", "false"].includes(p.value) ? p.value : ""
                        }
                        onChange={(e) => update({ value: e.target.value })}
                      >
                        <option value="">Select value</option>
                        <option value="true">True</option>
                        <option value="false">False</option>
                      </select>
                    ) : p.type !== "number" ? (
                      <textarea
                        required
                        dir="auto"
                        className={
                          p.type === "json" ? "!h-24 font-mono" : "!h-16"
                        }
                        maxLength={4096}
                        value={p.value}
                        onChange={(e) => update({ value: e.target.value })}
                      />
                    ) : (
                      <input
                        dir="auto"
                        required
                        maxLength={4096}
                        inputMode="decimal"
                        value={p.value}
                        onChange={(e) => update({ value: e.target.value })}
                      />
                    )}
                  </Field>
                </div>
              </Definition>
            );
          })}
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="font-semibold">Signals ({signals.length})</h2>
            <button
              type="button"
              className="btn"
              disabled={signals.length >= 128}
              onClick={() => {
                setDirty(true);
                setSignals([
                  ...signals,
                  {
                    key: "",
                    label: "",
                    unit: "",
                    protocol: "",
                    sourceRef: "",
                    settings: "{}",
                  },
                ]);
              }}
            >
              <Plus size={16} />
              Add signal
            </button>
          </div>
          {signals.map((s, i) => {
            function update(change: Partial<OemSignal>) {
              setSignals(
                signals.map((item, n) =>
                  n === i ? { ...item, ...change } : item,
                ),
              );
            }
            return (
              <Definition
                key={i}
                entry={s}
                label={"Signal " + (i + 1)}
                update={update}
                remove={() => {
                  setDirty(true);
                  setSignals(signals.filter((_, n) => n !== i));
                }}
              >
                <Field label="Protocol">
                  <input
                    required
                    maxLength={40}
                    list="oem-protocols"
                    value={s.protocol}
                    onChange={(e) => update({ protocol: e.target.value })}
                  />
                </Field>
                <div className="md:col-span-2">
                  <Field label="Source reference">
                    <input
                      required
                      maxLength={120}
                      value={s.sourceRef}
                      onChange={(e) => update({ sourceRef: e.target.value })}
                    />
                  </Field>
                </div>
                <div className="sm:col-span-full">
                  <Field label="Settings (JSON object)">
                    <textarea
                      required
                      className="!h-20 font-mono"
                      maxLength={4096}
                      value={s.settings}
                      onChange={(e) => update({ settings: e.target.value })}
                    />
                  </Field>
                </div>
              </Definition>
            );
          })}
          <datalist id="oem-protocols">
            {["modbus-tcp", "modbus-rtu", "opc-ua", "mqtt"].map((protocol) => (
              <option value={protocol} key={protocol} />
            ))}
          </datalist>
        </fieldset>
        {error && <ErrorState error={error} />}
        <FormActions close={cancel} busy={busy} label="Save draft" />
      </form>
    </>
  );
}
