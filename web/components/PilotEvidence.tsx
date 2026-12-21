"use client";
import { useEffect, useState } from "react";
import { Download } from "lucide-react";
import { api } from "../lib/api";
import PilotWorkflow from "./PilotWorkflow";
import { ErrorState } from "./Ui";
import { timestamp } from "./DataTable";

type Gate = {
  category: string;
  reviewedPass: number;
  reviewedOther: number;
  draft: number;
  retired: number;
};
type Evidence = {
  category: string;
  evidenceSource: string | null;
  lifecycle: string;
  outcome: string;
  count: number;
};
type CaseCoverage = {
  category: string;
  draft: number;
  retired: number;
  reviewedWithoutResult: number;
  reviewedPassOnly: number;
  reviewedOther: number;
};
type Report = {
  schemaVersion: number;
  reportKind: string;
  generatedAt: string;
  projectId: string;
  profileRevision: string;
  projectLifecycle: string;
  profileLifecycle: string;
  industry: string;
  physicalAcceptance: string;
  gates: Gate[];
  validationGroups: Evidence[];
  caseCoverage: CaseCoverage[];
};

export default function PilotEvidence({
  id,
  manage = false,
}: {
  id: string;
  manage?: boolean;
}) {
  const [exporting, setExporting] = useState(false),
    [exportError, setExportError] = useState("");
  const [report, setReport] = useState<Report | null>(null),
    [error, setError] = useState(""),
    [refresh, setRefresh] = useState(0);
  useEffect(() => {
    const abort = new AbortController();
    api<Report>(
      "engineering/project/" + id + "/pilot-evidence",
      "GET",
      undefined,
      abort.signal,
    )
      .then((result) => {
        if (!abort.signal.aborted) setReport(result);
      })
      .catch((e) => {
        if (!abort.signal.aborted) setError(e.message);
      });
    return () => abort.abort();
  }, [id, refresh]);
  function refreshReport() {
    setReport(null);
    setError("");
    setRefresh((value) => value + 1);
  }
  async function downloadHandover() {
    setExporting(true);
    setExportError("");
    try {
      const data = await api<{
        schemaVersion: number;
        packageKind: string;
        project: { id: string };
      }>("engineering/project/" + id + "/handover-package");
      if (
        data.schemaVersion !== 1 ||
        data.packageKind !== "project-documentation-handover" ||
        data.project.id !== id
      )
        throw Error("Invalid handover package.");
      const url = URL.createObjectURL(
        new Blob([JSON.stringify(data, null, 2)], { type: "application/json" }),
      );
      const a = document.createElement("a");
      a.href = url;
      a.download = "axonforge-project-handover-" + id + ".json";
      a.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      setExportError((e as Error).message);
    } finally {
      setExporting(false);
    }
  }
  function download() {
    if (!report) return;
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(report, null, 2)], { type: "application/json" }),
    );
    const a = document.createElement("a");
    a.href = url;
    a.download = "axonforge-pilot-evidence-" + id + ".json";
    a.click();
    URL.revokeObjectURL(url);
  }
  return (
    <section className="border-t border-line pt-4 grid gap-3 min-w-0">
      <PilotWorkflow id={id} manage={manage} refreshReport={refreshReport} />
      <div className="flex flex-wrap justify-between items-center gap-2">
        <h2 className="font-semibold">Pilot documentation evidence</h2>
        <div className="flex flex-wrap gap-2 items-center">
          <button
            className="btn"
            type="button"
            disabled={exporting}
            onClick={downloadHandover}
          >
            <Download size={16} /> Export handover package
          </button>
          {report && (
            <button className="btn" type="button" onClick={download}>
              <Download size={16} /> Export report
            </button>
          )}
        </div>
      </div>
      {exportError && <ErrorState error={exportError} />}
      {error ? (
        <>
          <ErrorState error={error} />
          <button
            type="button"
            className="btn w-fit"
            onClick={refreshReport}
          >
            Retry
          </button>
        </>
      ) : !report ? (
        <p role="status">Loading evidence…</p>
      ) : (
        <>
          <p className="text-sm">
            Documentation status only — physical acceptance is not established
            by this report.
          </p>
          <p className="text-muted text-sm">
            Industry: {report.industry}; profile: {report.profileLifecycle};
            project: {report.projectLifecycle}. Generated{" "}
            {timestamp(report.generatedAt)}.
          </p>
          <div className="overflow-x-auto">
            <table className="w-full text-sm text-left">
              <thead>
                <tr className="border-b border-line">
                  <th scope="col" className="p-2">
                    Checklist category
                  </th>
                  <th scope="col" className="p-2">
                    Reviewed pass
                  </th>
                  <th scope="col" className="p-2">
                    Reviewed other
                  </th>
                  <th scope="col" className="p-2">
                    Draft
                  </th>
                  <th scope="col" className="p-2">
                    Retired
                  </th>
                </tr>
              </thead>
              <tbody>
                {report.gates.map((g) => (
                  <tr key={g.category} className="border-b border-line">
                    <th scope="row" className="p-2 font-medium">
                      {g.category}
                    </th>
                    <td className="p-2">{g.reviewedPass}</td>
                    <td className="p-2">{g.reviewedOther}</td>
                    <td className="p-2">{g.draft}</td>
                    <td className="p-2">{g.retired}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <h3 className="font-medium">Test-case coverage</h3>
          {!report.caseCoverage?.length ? (
            <p className="text-muted text-sm">No test cases for this revision.</p>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm text-left">
                <thead>
                  <tr className="border-b border-line">
                    {["Environment", "Draft", "Retired", "Awaiting reviewed result", "Reviewed pass only", "Reviewed fail or blocked"].map((label) => (
                      <th scope="col" className="p-2" key={label}>{label}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {report.caseCoverage.map((c) => (
                    <tr key={c.category} className="border-b border-line">
                      <th scope="row" className="p-2 font-medium">{c.category}</th>
                      <td className="p-2">{c.draft}</td>
                      <td className="p-2">{c.retired}</td>
                      <td className="p-2">{c.reviewedWithoutResult}</td>
                      <td className="p-2">{c.reviewedPassOnly}</td>
                      <td className="p-2">{c.reviewedOther}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <h3 className="font-medium">Reported validation records</h3>
          {report.validationGroups.length === 0 ? (
            <p className="text-muted text-sm">
              No validation records for this revision.
            </p>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm text-left">
                <thead>
                  <tr className="border-b border-line">
                    {[
                      "Category",
                      "Source",
                      "Status",
                      "Reported outcome",
                      "Count",
                    ].map((x) => (
                      <th scope="col" className="p-2" key={x}>
                        {x}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {report.validationGroups.map((g, i) => (
                    <tr key={i} className="border-b border-line">
                      <td className="p-2">{g.category}</td>
                      <td className="p-2">
                        {g.evidenceSource ?? "Unclassified"}
                      </td>
                      <td className="p-2">{g.lifecycle}</td>
                      <td className="p-2">{g.outcome}</td>
                      <td className="p-2">{g.count}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </section>
  );
}
