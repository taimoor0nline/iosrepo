"use client";
import { useEffect, useState, type FormEvent } from "react";
import { Download } from "lucide-react";
import { api } from "../lib/api";
import { Details, ErrorState, Field, FormActions, PageHeader } from "./Ui";
import { timestamp } from "./DataTable";
type Verification = {
  state: "verified" | "mismatch" | "not-stored";
  fileName: string | null;
  size: number | null;
  declaredDigest: string | null;
  storedDigest: string | null;
  attachedBy: string | null;
  attachedAt: string | null;
};
type Row = { id: string; name: string; version: string; digest: string | null };
function endpoint(kind: string, id: string) {
  return "engineering/" + kind + "/" + id + "/artifact";
}
export function StoredEvidenceSummary({
  kind,
  id,
}: {
  kind: string;
  id: string;
}) {
  const [data, setData] = useState<Verification | null>(null),
    [error, setError] = useState(""),
    [downloading, setDownloading] = useState(false),
    [downloadError, setDownloadError] = useState("");
  async function download() {
    setDownloading(true);
    setDownloadError("");
    try {
      const artifact = await api<{
        fileName: string;
        digest: string;
        base64: string;
      }>(endpoint(kind, id) + "/download");
      if (artifact.digest !== data?.storedDigest)
        throw Error("Artifact digest changed.");
      const bytes = Uint8Array.from(atob(artifact.base64), (ch) =>
        ch.charCodeAt(0),
      );
      const url = URL.createObjectURL(
        new Blob([bytes], { type: "application/octet-stream" }),
      );
      const a = document.createElement("a");
      a.href = url;
      a.download = artifact.fileName;
      a.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      setDownloadError((e as Error).message);
    } finally {
      setDownloading(false);
    }
  }
  useEffect(() => {
    const c = new AbortController();
    api<Verification>(endpoint(kind, id), "GET", undefined, c.signal)
      .then(setData)
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [kind, id]);
  return (
    <section className="border-t border-line pt-4 grid gap-3">
      <h2 className="font-semibold">Stored artifact integrity</h2>
      {error ? (
        <ErrorState error={error} />
      ) : !data ? (
        <p role="status">Checking stored bytes…</p>
      ) : (
        <>
          <p role="status">
            {data.state === "verified"
              ? "Server SHA-256 matches the declared digest."
              : data.state === "mismatch"
                ? "Integrity mismatch — do not rely on this artifact."
                : "No server-stored artifact; declared digest only."}
          </p>
          {data.state !== "not-stored" && (
            <Details
              values={[
                ["File", data.fileName ?? "—"],
                ["Bytes", String(data.size)],
                ["Recomputed SHA-256", data.storedDigest ?? "—"],
                ["Attached by", data.attachedBy ?? "—"],
                [
                  "Attached at",
                  data.attachedAt ? timestamp(data.attachedAt) : "—",
                ],
              ]}
            />
          )}
          {data.state === "verified" && (
            <div>
              <button
                type="button"
                className="btn"
                disabled={downloading}
                onClick={download}
              >
                <Download size={16} /> Download verified bytes
              </button>
            </div>
          )}
          {downloadError && <ErrorState error={downloadError} />}
          <p className="text-sm text-muted">
            Integrity does not establish authenticity, test execution or
            hardware acceptance.
          </p>
        </>
      )}
    </section>
  );
}
export function StoredEvidenceAttach({
  kind,
  row,
  close,
  saved,
}: {
  kind: string;
  row: Row;
  close: () => void;
  saved: () => void;
}) {
  const [file, setFile] = useState<File | null>(null),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy || !file) return;
    if (file.size < 1 || file.size > 1048576) {
      setError("Select a nonempty file up to 1 MiB.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      const bytes = new Uint8Array(await file.arrayBuffer());
      await api(endpoint(kind, row.id), "POST", {
        version: row.version,
        fileName: file.name,
        base64: btoa(Array.from(bytes, (b) => String.fromCharCode(b)).join("")),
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
      <PageHeader title={"Store evidence — " + row.name} />
      <form className="panel p-5 max-w-4xl grid gap-4" onSubmit={submit}>
        <Details values={[["Declared digest", row.digest ?? "—"]]} />
        <p>
          The server verifies the original bytes against the declared SHA-256
          and retains an immutable bounded artifact. A new record is required to
          replace stored evidence.
        </p>
        <Field label="Evidence file (up to 1 MiB)">
          <input
            type="file"
            required
            disabled={busy}
            onChange={(e) => setFile(e.target.files?.[0] ?? null)}
          />
        </Field>
        {error && <ErrorState error={error} />}
        <FormActions
          close={() => {
            if (!file || window.confirm("Discard selected file?")) close();
          }}
          busy={busy}
          label="Verify and store"
        />
      </form>
    </>
  );
}

export function ResultManifestImport({
  close,
  saved,
}: {
  close: () => void;
  saved: () => void;
}) {
  const [file, setFile] = useState<File | null>(null),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!file || busy) return;
    if (file.size < 1 || file.size > 16384) {
      setError("Select a JSON manifest up to 16 KiB.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      const bytes = new Uint8Array(await file.arrayBuffer());
      await api("engineering/validation/import-result", "POST", {
        base64: btoa(Array.from(bytes, (b) => String.fromCharCode(b)).join("")),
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
      <PageHeader title="Import external result" />
      <form className="panel p-5 max-w-4xl grid gap-4" onSubmit={submit}>
        <p>
          Import a version 1 simulation, inspection, bench, HIL or site JSON manifest.
          Bench, HIL and site results require the reviewed test case and project
          revision. Site results also require the asset’s site ID. The original
          file is retained for independent review.
        </p>
        <Field label="Result manifest (JSON, up to 16 KiB)">
          <input
            type="file"
            accept=".json,application/json"
            required
            disabled={busy}
            onChange={(e) => setFile(e.target.files?.[0] ?? null)}
          />
        </Field>
        {error && <ErrorState error={error} />}
        <FormActions
          close={() => {
            if (!file || window.confirm("Discard selected file?")) close();
          }}
          busy={busy}
          label="Import draft"
        />
      </form>
    </>
  );
}
