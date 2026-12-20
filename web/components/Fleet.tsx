"use client";
import { useState } from "react";
import { Eye, ArrowLeft, FileDown, ScanLine } from "lucide-react";
import type { Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { IconButton, PageHeader, RowMenu } from "./Ui";
import { RecordDetails } from "./Forms";
import { AssetHandoffDialog, CaptureHandoffDialog } from "./Handoff";
type FleetRow = Audited & {
  code: string;
  name: string;
  siteName: string;
  assetStatus: string;
  dataStatus: string;
  approvedChannels: number;
  measuredChannels: number;
  linkedGateways: number;
  onlineGateways: number;
  lastGoodMeasuredAt: string | null;
  lastGoodFixtureAt: string | null;
  unacknowledgedAdvisories: number;
  retrofitProjects: number;
};
const labels: Record<string, string> = {
  "recent-measured": "Recent good measured data",
  "stale-measured": "Stale good measured data",
  "fixture-only": "Fixture data only",
  "no-data": "No good data",
};
const columns: Column<FleetRow>[] = [
  { key: "code", label: "Asset code", sort: true, cell: (x) => x.code },
  { key: "name", label: "Asset", sort: true, cell: (x) => x.name },
  { key: "siteName", label: "Site", sort: true, cell: (x) => x.siteName },
  {
    key: "assetStatus",
    label: "Asset status",
    sort: true,
    cell: (x) => x.assetStatus,
  },
  {
    key: "dataStatus",
    label: "Data status",
    sort: true,
    cell: (x) => labels[x.dataStatus] ?? x.dataStatus,
  },
  {
    key: "onlineGateways",
    label: "Gateways online / linked",
    sort: true,
    cell: (x) => x.onlineGateways + " / " + x.linkedGateways,
  },
  {
    key: "approvedChannels",
    label: "Approved channels",
    sort: true,
    cell: (x) => x.approvedChannels,
  },
  {
    key: "lastGoodMeasuredAt",
    label: "Last good measured",
    sort: true,
    cell: (x) => (x.lastGoodMeasuredAt ? timestamp(x.lastGoodMeasuredAt) : "—"),
  },
  {
    key: "unacknowledgedAdvisories",
    label: "Unacknowledged advisories",
    sort: true,
    cell: (x) => x.unacknowledgedAdvisories,
  },
  {
    key: "retrofitProjects",
    label: "Retrofit projects",
    sort: true,
    cell: (x) => x.retrofitProjects,
  },
  ...auditColumns<FleetRow>(),
];
export default function Fleet() {
  const [row, setRow] = useState<FleetRow | null>(null);
  const [handoff, setHandoff] = useState<FleetRow | null>(null);
  const [capture, setCapture] = useState<FleetRow | null>(null);
  if (row)
    return (
      <>
        <PageHeader title={row.name} />
        <div className="panel p-5 max-w-4xl grid gap-4">
          <IconButton label="Back to fleet" click={() => setRow(null)}>
            <ArrowLeft size={18} />
          </IconButton>
          <RecordDetails
            record={row}
            fields={[
              ["Asset code", row.code],
              ["Site", row.siteName],
              ["Asset status", row.assetStatus],
              ["Data status", labels[row.dataStatus]],
              ["Approved channels", String(row.approvedChannels)],
              ["Measured channels", String(row.measuredChannels)],
              [
                "Online / linked gateways",
                row.onlineGateways + " / " + row.linkedGateways,
              ],
              [
                "Last good measured observation",
                row.lastGoodMeasuredAt
                  ? timestamp(row.lastGoodMeasuredAt)
                  : "—",
              ],
              [
                "Last good fixture observation",
                row.lastGoodFixtureAt ? timestamp(row.lastGoodFixtureAt) : "—",
              ],
              [
                "Unacknowledged advisories",
                String(row.unacknowledgedAdvisories),
              ],
              [
                "Active or reviewed retrofit projects",
                String(row.retrofitProjects),
              ],
            ]}
          />
        </div>
      </>
    );
  return (
    <>
      <PageHeader title="Fleet monitoring" />
      <p className="text-sm mb-3">
        Data recency uses the latest good-quality measured sample within five
        minutes. A gateway is online if its active credential reported within 90
        seconds. Neither indicates equipment safety or readiness.
      </p>
      <DataTable
        endpoint="fleet"
        columns={columns}
        sort="code"
        statuses={[
          "recent-measured",
          "stale-measured",
          "fixture-only",
          "no-data",
        ]}
        actions={(x) => (
          <>
            <IconButton label={"View " + x.name} click={() => setRow(x)}>
              <Eye size={16} />
            </IconButton>
            <RowMenu label={"More actions for " + x.name}>
              <button
                type="button"
                className="btn justify-start"
                onClick={() => setHandoff(x)}
              >
                <FileDown size={16} /> Export asset handoff
              </button>
              <button
                type="button"
                className="btn justify-start"
                onClick={() => setCapture(x)}
              >
                <ScanLine size={16} /> Export simulation capture
              </button>
            </RowMenu>
          </>
        )}
      />
      {capture && (
        <CaptureHandoffDialog
          id={capture.id}
          code={capture.code}
          close={() => setCapture(null)}
        />
      )}
      {handoff && (
        <AssetHandoffDialog
          id={handoff.id}
          code={handoff.code}
          close={() => setHandoff(null)}
        />
      )}
    </>
  );
}
