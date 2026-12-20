"use client";
import { useEffect, useState } from "react";
import { api } from "../lib/api";
import { Field, ErrorState, Details } from "./Ui";
import { PageMutationForm } from "./Forms";
import { Lookup } from "./Workspace";

type Case = {
  id: string;
  version: string;
  projectId: string;
  profileRevision: string;
  category: string;
  lifecycle: string;
  reference: string;
  detail: string;
};
type Result = {
  id: string;
  version: string;
  name: string;
  projectId: string | null;
  profileRevision: string;
  category: string | null;
};

export default function ValidationCaseLink({
  row,
  close,
  saved,
}: {
  row: Result;
  close: () => void;
  saved: () => void;
}) {
  const [id, setId] = useState(""),
    [selected, setSelected] = useState<Case | null>(null);
  const [error, setError] = useState(""),
    [reference, setReference] = useState("");
  useEffect(() => {
    if (!id) return;
    const abort = new AbortController();
    api<Case>("engineering/test-case/" + id, "GET", undefined, abort.signal)
      .then((c) => {
        if (abort.signal.aborted) return;
        setSelected(c);
        if (
          c.lifecycle !== "reviewed" ||
          c.projectId !== row.projectId ||
          c.profileRevision !== row.profileRevision ||
          c.category !== row.category
        )
          setError(
            "Select a reviewed test case in the same project, profile revision and environment.",
          );
      })
      .catch((e) => {
        if (!abort.signal.aborted) setError(e.message);
      });
    return () => abort.abort();
  }, [id, row.projectId, row.profileRevision, row.category]);
  async function save() {
    if (!selected || selected.id !== id || error)
      throw Error("Select a compatible reviewed test case.");
    await api("engineering/validation/" + row.id + "/link-test-case", "POST", {
      version: row.version,
      testCaseId: selected.id,
      testCaseVersion: selected.version,
      rollbackReference: reference,
    });
    saved();
  }
  return (
    <PageMutationForm
      title={"Link test case — " + row.name}
      label="Link evidence"
      close={close}
      save={save}
    >
      <Lookup
        endpoint="engineering/test-case"
        status="reviewed"
        label="Reviewed test case"
        value={id}
        change={(v) => {
          setSelected(null);
          setError("");
          setId(v);
        }}
      />
      <Field label="Rollback / disposition reference">
        <input
          required
          maxLength={120}
          value={reference}
          onChange={(e) => setReference(e.target.value)}
        />
      </Field>
      {selected && (
        <div className="md:col-span-2">
          <Details
            values={[
              ["Test procedure", selected.reference],
              ["Acceptance criteria", selected.detail],
              ["Case version", selected.version],
            ]}
          />
        </div>
      )}
      {error && (
        <div className="md:col-span-2">
          <ErrorState error={error} />
        </div>
      )}
      <p className="md:col-span-2 text-sm">
        Linking freezes the reported result and case revision. Independent
        review, verified evidence bytes for executed results, and separate
        physical authorization are required. This does not execute rollback.
      </p>
    </PageMutationForm>
  );
}
