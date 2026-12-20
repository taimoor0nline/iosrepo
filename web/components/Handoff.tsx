"use client";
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
