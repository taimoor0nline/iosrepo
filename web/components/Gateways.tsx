"use client";

import { useEffect, useState } from "react";
import { Eye, Pencil, KeyRound, Ban } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { ErrorState, Field, IconButton, Modal, PageHeader } from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { Lookup } from "./Workspace";

type Edge = Audited & {
  code: string;
  name: string;
  siteId: string;
  siteName: string;
  lifecycle: string;
  connection: string;
  lastSeenAt?: string | null;
  sampledAt?: string | null;
  quality?: string | null;
  deviceStatus?: string | null;
};
type Enrollment = { enrollmentCode: string; expiresAt: string };
type Action = "create" | "view" | "edit" | "renew" | "revoke";
const root = "edge-management";

export default function Gateways() {
  const [enabled, setEnabled] = useState<boolean | null>(null);
  const [error, setError] = useState("");
  const [action, setAction] = useState<Action | null>(null);
  const [row, setRow] = useState<Edge | null>(null);
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [site, setSite] = useState("");
  const [issued, setIssued] = useState<Enrollment | null>(null);
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    api<{ enabled: boolean }>(
      root + "/settings",
      "GET",
      undefined,
      controller.signal,
    )
      .then((r) => setEnabled(r.enabled))
      .catch((e) => {
        if (!controller.signal.aborted) setError(e.message);
      });
    return () => controller.abort();
  }, []);

  const columns: Column<Edge>[] = [
    { key: "code", label: "Code", sort: true, cell: (x) => x.code },
    { key: "name", label: "Name", sort: true, cell: (x) => x.name },
    { key: "siteName", label: "Site", sort: true, cell: (x) => x.siteName },
    {
      key: "lifecycle",
      label: "Lifecycle",
      sort: true,
      cell: (x) => x.lifecycle,
    },
    {
      key: "connection",
      label: "Connection",
      sort: true,
      cell: (x) => x.connection,
    },
    {
      key: "lastSeenAt",
      label: "Last contact",
      sort: true,
      cell: (x) => (x.lastSeenAt ? timestamp(x.lastSeenAt) : "—"),
    },
    ...auditColumns<Edge>(),
  ];
  function open(a: Action, item: Edge | null = null) {
    setRow(item);
    setAction(a);
    setName(item?.name ?? "");
    setCode("");
    setSite("");
  }
  function close() {
    setAction(null);
    setRow(null);
  }
  function saved() {
    close();
    setRevision((x) => x + 1);
  }
  async function save() {
    if (action === "create") {
      setIssued(
        await api<Enrollment>(root, "POST", { code, name, siteId: site }),
      );
    } else if (row && action === "edit") {
      await api(root + "/" + row.id, "PUT", { name, version: row.version });
    } else if (row && action === "renew") {
      setIssued(
        await api<Enrollment>(root + "/" + row.id + "/enrollment", "POST", {
          version: row.version,
        }),
      );
    } else if (row && action === "revoke") {
      await api(root + "/" + row.id + "/revoke", "POST", {
        version: row.version,
      });
    }
    saved();
  }
  return (
    <>
      <PageHeader
        title="Gateways"
        create={enabled ? () => open("create") : undefined}
      />
      {error && <ErrorState error={error} />}
      {enabled === null && !error && (
        <p role="status">Loading gateway settings…</p>
      )}
      {enabled === false && (
        <p className="panel p-4">
          Gateway enrollment is disabled by the deployment administrator.
        </p>
      )}
      {enabled && (
        <DataTable
          endpoint={root}
          columns={columns}
          sort="code"
          statuses={[
            "unprovisioned",
            "pending",
            "expired",
            "active",
            "revoked",
          ]}
          revision={revision}
          actions={(x) => (
            <>
              <IconButton
                label={"View " + x.code}
                click={() => open("view", x)}
              >
                <Eye size={16} />
              </IconButton>
              <IconButton
                label={"Edit " + x.code}
                click={() => open("edit", x)}
              >
                <Pencil size={16} />
              </IconButton>
              <IconButton
                label={"Issue enrollment " + x.code}
                click={() => open("renew", x)}
              >
                <KeyRound size={16} />
              </IconButton>
              {x.lifecycle !== "revoked" && (
                <IconButton
                  label={"Revoke " + x.code}
                  click={() => open("revoke", x)}
                >
                  <Ban size={16} />
                </IconButton>
              )}
            </>
          )}
        />
      )}
      {action === "view" && row && (
        <Modal title={row.name} close={close}>
          <RecordDetails
            record={row}
            fields={[
              ["Code", row.code],
              ["Name", row.name],
              ["Site", row.siteName],
              ["Lifecycle", row.lifecycle],
              ["Connection", row.connection],
              [
                "Last contact",
                row.lastSeenAt ? timestamp(row.lastSeenAt) : "Never",
              ],
              ["Device sample", row.sampledAt ? timestamp(row.sampledAt) : "—"],
              ["Quality", row.quality ?? "—"],
              ["Device status", row.deviceStatus ?? "—"],
            ]}
          />
        </Modal>
      )}
      {(action === "create" || action === "edit") && (
        <MutationForm
          title={action === "create" ? "Create gateway" : "Edit gateway"}
          close={close}
          save={save}
        >
          {action === "create" && (
            <Field label="Code">
              <input
                required
                maxLength={64}
                value={code}
                onChange={(e) => setCode(e.target.value)}
              />
            </Field>
          )}
          <Field label="Name">
            <input
              required
              maxLength={200}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </Field>
          {action === "create" && (
            <Lookup
              endpoint="workspace/sites"
              label="Site"
              value={site}
              change={setSite}
            />
          )}
        </MutationForm>
      )}
      {(action === "renew" || action === "revoke") && row && (
        <MutationForm
          title={action === "renew" ? "Issue new enrollment" : "Revoke gateway"}
          label={action === "renew" ? "Issue code" : "Revoke"}
          close={close}
          save={save}
          warning
        >
          <p>
            {action === "renew"
              ? "Issue a new one-time enrollment code and invalidate the previous device credential?"
              : "Revoke this gateway's enrollment and device credential?"}
          </p>
        </MutationForm>
      )}
      {issued && (
        <Modal title="Enrollment code" close={() => setIssued(null)}>
          <p className="text-sm mb-3">
            Expires {timestamp(issued.expiresAt)}. Copy it securely to the
            authorized Unix gateway or AxonForge Desktop Agent. It cannot be
            retrieved later.
          </p>
          <p className="text-sm mb-3">
            <a
              className="underline"
              href="https://github.com/taimoor0nline/iosrepo/blob/main/docs/architecture/desktop-agent.md"
              target="_blank"
              rel="noreferrer"
            >
              Desktop setup and installation
            </a>
          </p>
          <code className="block select-all break-all rounded border border-line p-3 text-sm">
            {issued.enrollmentCode}
          </code>
        </Modal>
      )}
    </>
  );
}
