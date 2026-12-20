"use client";
import { useEffect, useState, type FormEvent } from "react";
import { api, ApiError } from "../lib/api";
import { ErrorState, Field, FormActions, PageHeader, Details } from "./Ui";

type Joint = {
  name: string;
  type: string;
  parent: string;
  child: string;
  originXyz: number[];
  originRpy: number[];
  axis: number[] | null;
  lower: number | null;
  upper: number | null;
  effort: number | null;
  velocity: number | null;
};
type Model = {
  sha256: string;
  robotName: string;
  rootLink: string;
  links: string[];
  joints: Joint[];
};

export function ArtifactDigest({ change }: { change: (sha: string) => void }) {
  const [busy, setBusy] = useState(false),
    [message, setMessage] = useState(""),
    [error, setError] = useState("");
  async function digest(file: File | undefined) {
    setMessage("");
    setError("");
    if (!file) return;
    if (file.size < 1 || file.size > 64 * 1024 * 1024) {
      setError("Choose a nonempty file up to 64 MiB.");
      return;
    }
    setBusy(true);
    try {
      if (!crypto.subtle)
        throw Error("A secure browser context is required for SHA-256.");
      const hash = Array.from(
        new Uint8Array(
          await crypto.subtle.digest("SHA-256", await file.arrayBuffer()),
        ),
      )
        .map((b) => b.toString(16).padStart(2, "0"))
        .join("");
      change(hash);
      setMessage("SHA-256 computed locally. File contents were not uploaded.");
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="grid gap-1">
      <Field label="Compute SHA-256 from local file (optional)">
        <input
          type="file"
          disabled={busy}
          onChange={(e) => void digest(e.target.files?.[0])}
        />
      </Field>
      {busy && <p role="status">Calculating SHA-256…</p>}
      {message && (
        <p role="status" className="text-sm">
          {message}
        </p>
      )}
      {error && <ErrorState error={error} />}
    </div>
  );
}
export function UrdfAttach({
  row,
  close,
  saved,
}: {
  row: { id: string; name: string; version: string; digest: string | null };
  close: () => void;
  saved: () => void;
}) {
  const [file, setFile] = useState<File | null>(null),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy || !file) return;
    if (file.size < 1 || file.size > 16384) {
      setError("Choose an expanded URDF XML file of at most 16 KiB.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      const bytes = new Uint8Array(await file.arrayBuffer());
      const base64 = btoa(
        Array.from(bytes, (b) => String.fromCharCode(b)).join(""),
      );
      await api("robot-models/" + row.id + "/structure", "POST", {
        version: row.version,
        base64,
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
      <PageHeader title={"Import URDF — " + row.name} />
      <form onSubmit={submit} className="panel p-5 max-w-4xl grid gap-4">
        <p>
          Import an expanded URDF file matching the draft artifact hash.
          Structural validation checks links, joints, tree connectivity and
          supported joint limits; it does not run a simulation or approve
          hardware.
        </p>
        <Details values={[["Declared SHA-256", row.digest ?? "—"]]} />
        <fieldset className="grid gap-4" disabled={busy}>
          <Field label="URDF file">
            <input
              required
              type="file"
              accept=".urdf,.xml"
              onChange={(e) => setFile(e.target.files?.[0] ?? null)}
            />
          </Field>
        </fieldset>
        {error && <ErrorState error={error} />}
        <FormActions
          close={() => {
            if (!file || window.confirm("Discard selected file?")) close();
          }}
          busy={busy}
          label="Validate and attach"
        />
      </form>
    </>
  );
}
export function UrdfSummary({ id }: { id: string }) {
  const [model, setModel] = useState<Model | null>(null),
    [error, setError] = useState(""),
    [loading, setLoading] = useState(true);
  useEffect(() => {
    const c = new AbortController();
    api<Model>("robot-models/" + id + "/structure", "GET", undefined, c.signal)
      .then(setModel)
      .catch((e) => {
        if (!c.signal.aborted && !(e instanceof ApiError && e.status === 404))
          setError(e.message);
      })
      .finally(() => {
        if (!c.signal.aborted) setLoading(false);
      });
    return () => c.abort();
  }, [id]);
  if (loading) return <p role="status">Loading model structure…</p>;
  if (error) return <ErrorState error={error} />;
  if (!model)
    return (
      <p className="text-sm">
        No validated URDF structure attached to this revision.
      </p>
    );
  return (
    <section className="grid gap-3 border-t border-line pt-3">
      <h2 className="font-semibold">Validated URDF structure</h2>
      <Details
        values={[
          ["Robot", model.robotName],
          ["Root link", model.rootLink],
          ["Links", model.links.length],
          ["Joints", model.joints.length],
          ["Verified SHA-256", model.sha256],
        ]}
      />
      <details>
        <summary className="cursor-pointer">
          Links ({model.links.length})
        </summary>
        <ul className="list-disc pl-6 mt-2">
          {model.links.map((x) => (
            <li key={x}>{x}</li>
          ))}
        </ul>
      </details>
      <details>
        <summary className="cursor-pointer">
          Joints ({model.joints.length})
        </summary>
        <div className="grid gap-2 mt-2">
          {model.joints.map((j) => (
            <details key={j.name} className="border border-line rounded p-2">
              <summary className="cursor-pointer">
                {j.name} — {j.type}
              </summary>
              <Details
                values={[
                  ["Parent", j.parent],
                  ["Child", j.child],
                  ["Origin XYZ", j.originXyz.join(", ")],
                  ["Origin RPY", j.originRpy.join(", ")],
                  ["Axis", j.axis?.join(", ") ?? "—"],
                  ["Lower", j.lower ?? "—"],
                  ["Upper", j.upper ?? "—"],
                  ["Effort", j.effort ?? "—"],
                  ["Velocity", j.velocity ?? "—"],
                ]}
              />
            </details>
          ))}
        </div>
      </details>
    </section>
  );
}
