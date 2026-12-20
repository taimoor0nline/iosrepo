"use client";
import { useState, useEffect } from "react";
import { Eye, LogOut, Mail } from "lucide-react";
import { api, type Asset, type Delivery, type Session } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { PageHeader, IconButton, Modal, ErrorState } from "./Ui";
import { MutationForm, RecordDetails } from "./Forms";
import { useIdentity } from "./Shell";
export function Assets() {
  const me = useIdentity();
  const [selected, setSelected] = useState<Asset | null>(null);
  const cols: Column<Asset>[] = [
    { key: "code", label: "Code", sort: true, cell: (x) => x.code },
    { key: "name", label: "Name", sort: true, cell: (x) => x.name },
    { key: "status", label: "Status", sort: true, cell: (x) => x.status },
    ...auditColumns<Asset>(),
  ];
  return (
    <>
      <PageHeader title="Assets" />
      <DataTable
        endpoint="assets"
        actorNames={!me.isPartner}
        columns={cols}
        sort="code"
        statuses={["planned", "active", "inactive"]}
        actions={(x) => (
          <IconButton label={"View " + x.code} click={() => setSelected(x)}>
            <Eye size={16} />
          </IconButton>
        )}
      />
      {selected && (
        <Modal title={selected.name} close={() => setSelected(null)}>
          <RecordDetails
            record={selected}
            actorNames={!me.isPartner}
            fields={[
              ["Code", selected.code],
              ["Name", selected.name],
              ["Site", selected.siteId],
              ["Status", selected.status],
            ]}
          />
        </Modal>
      )}
    </>
  );
}
export function Sessions({ userId }: { userId?: string }) {
  const [selected, setSelected] = useState<Session | null>(null),
    [revision, setRevision] = useState(0);
  const cols: Column<Session>[] = [
    {
      key: "issuedAt",
      label: "Issued at",
      sort: true,
      cell: (x) => timestamp(x.issuedAt),
    },
    {
      key: "expiresAt",
      label: "Expires at",
      sort: true,
      cell: (x) => timestamp(x.expiresAt),
    },
    {
      key: "isCurrent",
      label: "Session",
      cell: (x) => (x.isCurrent ? "Current" : "Other session"),
    },
  ];
  return (
    <>
      <PageHeader title={userId ? "User sessions" : "My sessions"} />
      <DataTable
        key={userId || "self"}
        endpoint="identity/sessions"
        columns={cols}
        sort="issuedAt"
        mode="sessions"
        extra={userId ? "&userId=" + encodeURIComponent(userId) : ""}
        revision={revision}
        actions={(x) => (
          <IconButton
            label={"Revoke " + (x.isCurrent ? "current session" : x.id)}
            click={() => setSelected(x)}
          >
            <LogOut size={16} />
          </IconButton>
        )}
      />
      {selected && (
        <MutationForm
          title="Revoke session"
          label="Revoke"
          close={() => setSelected(null)}
          save={async () => {
            await api("identity/sessions/" + selected.id, "DELETE");
            if (selected.isCurrent) {
              // eslint-disable-next-line @next/next/no-location-assign-relative-destination -- full reload discards authenticated client state
              window.location.assign("/login");
              return;
            }
            setSelected(null);
            setRevision((x) => x + 1);
          }}
        >
          <p>End this session? The affected user will need to sign in again.</p>
        </MutationForm>
      )}
    </>
  );
}
export function Email() {
  const [settings, setSettings] = useState<{
      enabled: boolean;
      sender: string | null;
    } | null>(null),
    [error, setError] = useState(""),
    [notice, setNotice] = useState(""),
    [confirm, setConfirm] = useState(false),
    [selected, setSelected] = useState<Delivery | null>(null),
    [revision, setRevision] = useState(0);
  useEffect(() => {
    const c = new AbortController();
    api<{ enabled: boolean; sender: string | null }>(
      "email/settings",
      "GET",
      undefined,
      c.signal,
    )
      .then(setSettings)
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, []);
  const cols: Column<Delivery>[] = [
    {
      key: "recipient",
      label: "Recipient",
      sort: true,
      cell: (x) => x.recipient,
    },
    { key: "template", label: "Template", sort: true, cell: (x) => x.template },
    { key: "status", label: "Status", sort: true, cell: (x) => x.status },
    { key: "attempts", label: "Attempts", sort: true, cell: (x) => x.attempts },
    ...auditColumns<Delivery>(),
  ];
  return (
    <>
      <PageHeader title="Email service" />
      {error && <ErrorState error={error} />}
      <div className="panel p-4 mb-4 flex flex-wrap gap-4 items-center justify-between">
        <div>
          <p className="font-semibold">SMTP configuration</p>
          <p className="text-muted">
            {settings
              ? settings.enabled
                ? "Enabled — " + settings.sender
                : "Disabled"
              : error
                ? "Unavailable"
                : "Loading…"}
          </p>
          <p className="text-xs text-muted mt-1">
            Transport credentials and encryption keys are managed by the
            deployment operator.
          </p>
        </div>
        {settings?.enabled && (
          <button className="btn btn-primary" onClick={() => setConfirm(true)}>
            <Mail size={16} />
            Send test email
          </button>
        )}
      </div>
      {notice && (
        <p role="status" className="panel p-3 mb-3 text-emerald-900">
          {notice}
        </p>
      )}
      <h2 className="font-semibold text-lg mb-2">Delivery history</h2>
      <DataTable
        endpoint="email/deliveries"
        columns={cols}
        sort="createdAt"
        statuses={["queued", "sent", "failed", "expired"]}
        revision={revision}
        actions={(x) => (
          <IconButton
            label={"View delivery " + x.id}
            click={() => setSelected(x)}
          >
            <Eye size={16} />
          </IconButton>
        )}
      />
      {selected && (
        <Modal title="Delivery details" close={() => setSelected(null)}>
          <RecordDetails
            record={selected}
            fields={[
              ["To", selected.recipient],
              ["Template", selected.template],
              ["Status", selected.status],
              ["Attempts", selected.attempts],
            ]}
          />
          {selected.status === "sent" && (
            <p className="mt-3 text-xs text-muted">
              Accepted by the SMTP server; inbox delivery is not confirmed.
            </p>
          )}
        </Modal>
      )}
      {confirm && (
        <MutationForm
          title="Send test email"
          label="Queue email"
          close={() => setConfirm(false)}
          save={async () => {
            await api("email/test", "POST");
            setConfirm(false);
            setNotice("Test email queued for your verified email address.");
            setRevision((x) => x + 1);
          }}
        >
          <p>
            A test email will be queued for your administrator-verified address.
          </p>
        </MutationForm>
      )}
    </>
  );
}
