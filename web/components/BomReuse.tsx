"use client";
import { useState } from "react";
import { api } from "../lib/api";
import { Field } from "./Ui";
import { PageMutationForm } from "./Forms";
import { Lookup } from "./Workspace";
export default function BomReuse({
  target,
  checklist = false,
  close,
  saved,
}: {
  target: { id: string; name: string; version: string };
  checklist?: boolean;
  close: () => void;
  saved: (count: number) => void;
}) {
  const [source, setSource] = useState(""),
    [prefix, setPrefix] = useState(""),
    [reference, setReference] = useState("");
  async function copy() {
    const result = await api<{ copiedRecords: number }>(
      "engineering/project/" +
        target.id +
        (checklist ? "/reuse-checklist" : "/reuse-bom"),
      "POST",
      {
        version: target.version,
        sourceProjectId: source,
        codePrefix: prefix,
        compatibilityReference: reference,
      },
    );
    saved(result.copiedRecords);
  }
  return (
    <PageMutationForm
      title={
        (checklist
          ? "Reuse checklist requirements — "
          : "Reuse reviewed BOM — ") + target.name
      }
      label={
        checklist
          ? "Create blocked draft requirements"
          : "Create draft BOM lines"
      }
      close={close}
      save={copy}
    >
      <div className="md:col-span-2">
        <p>
          {checklist
            ? "Copy up to 100 reviewed requirement categories from a reviewed project of the same industry and approved manufacturer/model. All new records are blocked drafts; source findings, documents and approvals are excluded."
            : "Reuse up to 100 reviewed BOM specifications from a reviewed project with the same approved manufacturer/model. Newly created lines are drafts and must be independently reviewed. No component serials, commissioning approvals or test results are copied."}
        </p>
      </div>
      <Lookup
        endpoint="engineering/project"
        status="reviewed"
        label="Reviewed source project"
        value={source}
        change={setSource}
      />
      <Field label="New line code prefix">
        <input
          required
          maxLength={48}
          pattern="[A-Za-z0-9_.-]+"
          value={prefix}
          onChange={(e) => setPrefix(e.target.value)}
        />
      </Field>
      <Field label="Compatibility review reference">
        <input
          required
          maxLength={120}
          value={reference}
          onChange={(e) => setReference(e.target.value)}
        />
      </Field>
    </PageMutationForm>
  );
}
