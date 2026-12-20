"use client";
import { useEffect, useState } from "react";
import { api } from "../lib/api";
import { ErrorState, Field } from "./Ui";
import { PageMutationForm } from "./Forms";

type Joint = { name: string; type: string };
export default function CalibrationEvidence({
  model,
  close,
  saved,
}: {
  model: { id: string; name: string; version: string };
  close: () => void;
  saved: (outcome: string) => void;
}) {
  const [joints, setJoints] = useState<Joint[]>([]),
    [loadError, setLoadError] = useState(""),
    [joint, setJoint] = useState("");
  const [code, setCode] = useState(""),
    [name, setName] = useState(""),
    [reference, setReference] = useState(""),
    [source, setSource] = useState("fixture");
  const [expected, setExpected] = useState(""),
    [observed, setObserved] = useState(""),
    [tolerance, setTolerance] = useState(""),
    [at, setAt] = useState("");
  useEffect(() => {
    const c = new AbortController();
    api<{ joints: Joint[] }>(
      "robot-models/" + model.id + "/structure",
      "GET",
      undefined,
      c.signal,
    )
      .then((x) => {
        const moving = x.joints.filter((j) => j.type !== "fixed");
        setJoints(moving);
        if (!moving.length)
          setLoadError("No moving joints in the validated model.");
      })
      .catch((e) => {
        if (!c.signal.aborted) setLoadError(e.message);
      });
    return () => c.abort();
  }, [model.id]);
  const unit =
    joints.find((j) => j.name === joint)?.type === "prismatic" ? "m" : "rad";
  async function submit() {
    if (
      !joint ||
      !expected.trim() ||
      !observed.trim() ||
      !tolerance.trim() ||
      !at
    )
      throw Error(
        "Select a joint and complete the reported numerical evidence.",
      );
    const result = await api<{ result: { outcome: string } }>(
      "engineering/robot-model/" + model.id + "/record-calibration",
      "POST",
      {
        version: model.version,
        code,
        name,
        jointName: joint,
        reference,
        evidenceSource: source,
        expected: Number(expected),
        observed: Number(observed),
        tolerance: Number(tolerance),
        observedAt: new Date(at).toISOString(),
      },
    );
    saved(result.result.outcome);
  }
  return (
    <PageMutationForm
      title={"Record joint calibration — " + model.name}
      label="Record draft evidence"
      close={close}
      save={submit}
    >
      <div className="md:col-span-2">
        <p>
          Document a reported joint comparison using the model’s unit and a
          separately documented tolerance. This records evidence only; it does
          not adjust or operate a robot.
        </p>
        {loadError && <ErrorState error={loadError} />}
      </div>
      <Field label="Evidence code">
        <input
          required
          maxLength={64}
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
      <Field label="Moving joint">
        <select
          aria-label="Moving joint"
          required
          value={joint}
          onChange={(e) => setJoint(e.target.value)}
        >
          <option value="">Select joint</option>
          {joints.map((j) => (
            <option key={j.name} value={j.name}>
              {j.name} ({j.type})
            </option>
          ))}
        </select>
      </Field>
      <Field label="Reported source">
        <select
          aria-label="Reported source"
          value={source}
          onChange={(e) => setSource(e.target.value)}
        >
          <option value="fixture">Software fixture</option>
          <option value="measured">Reported bench measurement</option>
        </select>
      </Field>
      <Field label={"Expected (" + unit + ")"}>
        <input
          type="number"
          step="any"
          required
          value={expected}
          onChange={(e) => setExpected(e.target.value)}
        />
      </Field>
      <Field label={"Observed (" + unit + ")"}>
        <input
          type="number"
          step="any"
          required
          value={observed}
          onChange={(e) => setObserved(e.target.value)}
        />
      </Field>
      <Field label={"Documented tolerance (" + unit + ")"}>
        <input
          type="number"
          step="any"
          required
          value={tolerance}
          onChange={(e) => setTolerance(e.target.value)}
        />
      </Field>
      <Field label="Evidence and tolerance reference">
        <input
          required
          maxLength={200}
          value={reference}
          onChange={(e) => setReference(e.target.value)}
        />
      </Field>
      <Field label="Observation date and time">
        <input
          type="datetime-local"
          required
          value={at}
          onChange={(e) => setAt(e.target.value)}
        />
      </Field>
    </PageMutationForm>
  );
}
