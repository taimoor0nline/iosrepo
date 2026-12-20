"use client";
import { useState } from "react";
import { Eye } from "lucide-react";
import { DataTable, timestamp, type Column } from "./DataTable";
import { Details, IconButton, Modal, PageHeader } from "./Ui";

type Observation = {
  id: string;
  channelId: string;
  channelCode: string;
  approvedRevision: string;
  assetId: string;
  gatewayId: string;
  siteId: string;
  protocol: string;
  sourceKind: string;
  unit: string;
  generation: number;
  sequence: number;
  observedAt: string;
  receivedAt: string;
  value: number;
  quality: string;
};
const columns: Column<Observation>[] = [
  {
    key: "observedAt",
    label: "Observed at",
    sort: true,
    cell: (x) => timestamp(x.observedAt),
  },
  {
    key: "channelCode",
    label: "Channel",
    sort: true,
    cell: (x) => x.channelCode,
  },
  { key: "value", label: "Value", sort: true, cell: (x) => String(x.value) },
  { key: "unit", label: "Unit", cell: (x) => x.unit },
  { key: "quality", label: "Quality", sort: true, cell: (x) => x.quality },
  { key: "sourceKind", label: "Provenance", cell: (x) => x.sourceKind },
  {
    key: "receivedAt",
    label: "Received at",
    sort: true,
    cell: (x) => timestamp(x.receivedAt),
  },
  { key: "protocol", label: "Protocol", cell: (x) => x.protocol },
];
export default function Observations() {
  const [row, setRow] = useState<Observation | null>(null);
  return (
    <>
      <PageHeader title="Telemetry history" />
      <DataTable
        endpoint="observations"
        columns={columns}
        sort="observedAt"
        mode="observations"
        actorNames={false}
        statuses={["good", "uncertain", "bad"]}
        actions={(x) => (
          <IconButton
            label={"View observation " + x.channelCode + " " + x.sequence}
            click={() => setRow(x)}
          >
            <Eye size={16} />
          </IconButton>
        )}
      />
      {row && (
        <Modal
          title={"Observation: " + row.channelCode}
          close={() => setRow(null)}
        >
          <Details
            values={[
              ["Observed at", row.observedAt],
              ["Received at", row.receivedAt],
              ["Value", String(row.value) + " " + row.unit],
              ["Quality", row.quality],
              ["Provenance", row.sourceKind],
              ["Protocol", row.protocol],
              ["Channel ID", row.channelId],
              ["Approved revision", row.approvedRevision],
              ["Asset", row.assetId],
              ["Gateway", row.gatewayId],
              ["Site", row.siteId],
              ["Generation", String(row.generation)],
              ["Sequence", String(row.sequence)],
            ]}
          />
        </Modal>
      )}
    </>
  );
}
