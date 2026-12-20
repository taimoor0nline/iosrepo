"use client";
import { useEffect, useState } from "react";
import { Eye } from "lucide-react";
import { api } from "../lib/api";
import { DataTable, type Column } from "./DataTable";
import { Details, ErrorState, IconButton, Modal, PageHeader } from "./Ui";

type Capabilities = {
  state: "available" | "disabled" | "unmapped" | "not-entitled";
  catalogEnabled: boolean;
};
type CatalogItem = {
  id: string;
  kind: string;
  sourceId: string;
  title: string;
  description: string;
  domainIds: string[];
  tags: string[];
  sourceKind: string;
};
const columns: Column<CatalogItem>[] = [
  { key: "title", label: "Title", cell: (x) => x.title },
  { key: "kind", label: "Type", cell: (x) => x.kind },
  { key: "sourceId", label: "Source ID", cell: (x) => x.sourceId },
  { key: "sourceKind", label: "Provenance", cell: (x) => x.sourceKind },
  { key: "tags", label: "Tags", cell: (x) => x.tags.join(", ") },
];
const messages = {
  disabled:
    "External simulation integration is disabled. AxonForge remains available in standalone mode.",
  unmapped:
    "No external simulation workspace has been configured for this workspace.",
  "not-entitled":
    "The external provider has not enabled catalog access for this workspace.",
};
export default function Simvora() {
  const [capabilities, setCapabilities] = useState<Capabilities | null>(null);
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);
  const [row, setRow] = useState<CatalogItem | null>(null);
  useEffect(() => {
    const abort = new AbortController();
    api<Capabilities>(
      "integrations/simvora/capabilities",
      "GET",
      undefined,
      abort.signal,
    )
      .then((value) => {
        if (!abort.signal.aborted) {
          setCapabilities(value);
          setError("");
        }
      })
      .catch((e) => {
        if (!abort.signal.aborted) {
          setCapabilities(null);
          setError(e.message);
        }
      });
    return () => abort.abort();
  }, [revision]);
  return (
    <>
      <PageHeader title="Simulation catalog" />
      {error ? (
        <ErrorState error={error} retry={() => setRevision((x) => x + 1)} />
      ) : !capabilities ? (
        <p role="status">Checking external simulation access…</p>
      ) : capabilities.catalogEnabled ? (
        <>
          <p className="mb-4 text-sm text-muted">
            Read-only external simulation references. These are not measured
            telemetry.
          </p>
          <DataTable
            endpoint="integrations/simvora/catalog"
            columns={columns}
            sort="title"
            mode="external"
            actorNames={false}
            actions={(x) => (
              <IconButton label={"View " + x.title} click={() => setRow(x)}>
                <Eye size={16} />
              </IconButton>
            )}
          />
        </>
      ) : (
        <div className="panel p-4" role="status">
          {capabilities.state === "available"
            ? "Catalog unavailable."
            : messages[capabilities.state]}
        </div>
      )}
      {row && (
        <Modal title={row.title} close={() => setRow(null)}>
          <Details
            values={[
              ["Reference", row.id],
              ["Source", row.sourceId],
              ["Type", row.kind],
              ["Provenance", row.sourceKind],
              ["Description", row.description],
              ["Domains", row.domainIds.join(", ")],
              ["Tags", row.tags.join(", ")],
            ]}
          />
        </Modal>
      )}
    </>
  );
}
