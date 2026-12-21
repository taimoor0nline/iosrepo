"use client";
import { useEffect, useState } from "react";
import { api, ApiError } from "../lib/api";
import { resultRequest, type StudioProject } from "../lib/provider-workflows";
import { MutationForm } from "./Forms";
import { Field, ErrorState } from "./Ui";
import { Lookup } from "./Workspace";

export default function StudioResultImport({
  close,
  saved,
}: {
  close: () => void;
  saved: (id: string) => void;
}) {
  const [runId, setRunId] = useState("");
  const [selected, setSelected] = useState("");
  const [project, setProject] = useState<StudioProject | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    if (!selected) return;
    const abort = new AbortController();
    api<StudioProject>(
      "engineering/project/" + selected,
      "GET",
      undefined,
      abort.signal,
    )
      .then((row) => {
        if (abort.signal.aborted) return;
        if (row.id !== selected || row.lifecycle === "retired") {
          setError("Select a current project.");
          return;
        }
        setProject(row);
      })
      .catch((e) => {
        if (!abort.signal.aborted) setError(e.message);
      });
    return () => abort.abort();
  }, [selected]);

  async function save() {
    const body = resultRequest(runId, selected, project);
    try {
      const result = await api<{ id: string }>(
        "integrations/simvora/results/import",
        "POST",
        body,
      );
      saved(result.id);
    } catch (e) {
      if (e instanceof ApiError) {
        if (e.status === 409)
          throw Error(
            "The run has already been imported or the project changed. Check validation evidence and reselect the project.",
          );
        if (e.status === 403 || e.status === 404)
          throw Error(
            "Check your Studio account link and confirm the run was released to this workspace.",
          );
      }
      throw e;
    }
  }

  return (
    <MutationForm
      title="Import Studio result"
      label="Import draft"
      close={close}
      save={save}
    >
      <p className="text-sm text-muted">
        Enter a completed run released to your linked account. It will be saved
        as a draft for software-in-the-loop review.
      </p>
      <Field label="Studio run ID">
        <input
          required
          value={runId}
          maxLength={64}
          autoComplete="off"
          spellCheck={false}
          onChange={(e) => setRunId(e.target.value)}
        />
      </Field>
      <Lookup
        endpoint="engineering/project"
        label="Project"
        value={selected}
        change={(value) => {
          setProject(null);
          setError("");
          setSelected(value);
        }}
      />
      {error ? (
        <ErrorState error={error} />
      ) : selected && !project ? (
        <p role="status">Loading project revision…</p>
      ) : (
        project && (
          <p className="break-all text-sm text-muted">
            Equipment profile revision {project.profileRevision}
          </p>
        )
      )}
    </MutationForm>
  );
}
