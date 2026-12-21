"use client";
import { useEffect, useState } from "react";
import { Eye, ExternalLink, Download } from "lucide-react";
import Link from "next/link";
import StudioResultImport from "./StudioResultImport";
import { canImportStudio } from "../lib/provider-workflows";
import { useIdentity } from "./Shell";
import { api } from "../lib/api";
import { DataTable, type Column } from "./DataTable";
import { Details, ErrorState, IconButton, Modal, PageHeader } from "./Ui";

type Capabilities = {
  state: "available" | "disabled" | "unmapped" | "not-entitled";
  catalogEnabled: boolean;
  launchEnabled: boolean;
  resultExchangeEnabled: boolean;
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
  const actor = useIdentity();
  const canLaunch = actor.permissions.includes("kinematics.use");
  const [importing, setImporting] = useState(false);
  const [imported, setImported] = useState("");
  const [launching, setLaunching] = useState(false);
  const [launchError, setLaunchError] = useState("");
  const [launch, setLaunch] = useState<{
    launchUrl: string;
    expiresAt: string;
  } | null>(null);
  const [capabilities, setCapabilities] = useState<Capabilities | null>(null);
  const mayImport = canImportStudio(actor, capabilities?.resultExchangeEnabled);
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
  async function prepareLaunch(item: CatalogItem) {
    setLaunching(true);
    setLaunch(null);
    setLaunchError("");
    try {
      setLaunch(
        await api<{ launchUrl: string; expiresAt: string }>(
          "integrations/simvora/launches",
          "POST",
          { simulatorReferenceId: item.id },
        ),
      );
    } catch (e) {
      setLaunchError(e instanceof Error ? e.message : "Launch unavailable");
    } finally {
      setLaunching(false);
    }
  }
  return (
    <>
      <PageHeader
        title="Simulation catalog"
        actions={
          mayImport && (
            <button
              type="button"
              className="btn btn-primary"
              onClick={() => {
                setImported("");
                setImporting(true);
              }}
            >
              <Download size={16} aria-hidden="true" /> Import result
            </button>
          )
        }
      />
      {mayImport && importing && (
        <StudioResultImport
          close={() => setImporting(false)}
          saved={(id) => {
            setImporting(false);
            setImported(id);
          }}
        />
      )}
      {imported && (
        <p className="mb-4 break-words text-sm" role="status">
          Studio result saved as simulation draft{" "}
          <span className="break-all">{imported}</span>.{" "}
          <Link href="/validation-evidence" className="underline">
            View validation evidence
          </Link>
        </p>
      )}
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
              <IconButton
                label={"View " + x.title}
                click={() => {
                  setLaunch(null);
                  setLaunchError("");
                  setRow(x);
                }}
              >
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
        <Modal
          title={row.title}
          close={() => {
            if (!launching) {
              setRow(null);
              setLaunch(null);
            }
          }}
        >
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
          {canLaunch && capabilities?.launchEnabled && (
            <div className="mt-4 flex flex-wrap items-center gap-3">
              <IconButton
                label="Prepare Studio launch"
                click={() => {
                  if (!launching) void prepareLaunch(row);
                }}
              >
                <ExternalLink size={16} />
              </IconButton>
              {launching && <span role="status">Preparing launch…</span>}
              {launchError && <p role="alert">{launchError}</p>}
              {launch && (
                <a
                  className="underline"
                  href={launch.launchUrl}
                  target="_blank"
                  rel="noopener noreferrer"
                  referrerPolicy="no-referrer"
                >
                  Open Simvora Studio (local login required)
                </a>
              )}
            </div>
          )}
        </Modal>
      )}
    </>
  );
}
