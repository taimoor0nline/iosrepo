"use client";
import { useEffect, useState, type ReactNode } from "react";
import {
  Eye,
  Pencil,
  Trash2,
  KeyRound,
  Unlock,
  Mail,
  Monitor,
  RefreshCw,
} from "lucide-react";
import Link from "next/link";
import { api, type Account, type Role } from "../lib/api";
import { DataTable, auditColumns, type Column } from "./DataTable";
import {
  PageHeader,
  Modal,
  Field,
  IconButton,
  ErrorState,
  RowMenu,
} from "./Ui";
import { MutationForm, RolePicker, RecordDetails, SecretDialog } from "./Forms";
type Credential = { token: string; expiresAt: string };
type Selection =
  | { kind: "create" }
  | {
      kind:
        | "view"
        | "edit"
        | "delete"
        | "unlock"
        | "rotate"
        | "recovery"
        | "emailRecovery"
        | "recipient"
        | "revoke";
      id: string;
    };

function UserForm({
  record,
  service,
  done,
  close,
  issued,
}: {
  record?: Account;
  service: boolean;
  done: () => void;
  close: () => void;
  issued: (x: Credential) => void;
}) {
  const [username, setUsername] = useState(record?.username || ""),
    [name, setName] = useState(record?.displayName || ""),
    [roleId, setRoleId] = useState(record?.roleId || ""),
    [additional, setAdditional] = useState<Pick<Role, "id" | "name">[]>(
      () =>
        record?.additionalRoleIds.map((id, index) => ({
          id,
          name: record.additionalRoleNames[index],
        })) ?? [],
    ),
    [enabled, setEnabled] = useState(record?.enabled ?? true),
    [password, setPassword] = useState("");
  return (
    <MutationForm
      title={
        record
          ? "Edit user"
          : service
            ? "Create service account"
            : "Create user"
      }
      close={close}
      save={async () => {
        if (record) {
          await api("identity/users/" + record.id, "PUT", {
            displayName: name,
            roleId,
            additionalRoleIds: additional.map((r) => r.id),
            enabled,
            version: record.version,
          });
          done();
        } else if (service) {
          const receipt = await api<Credential>("identity/services", "POST", {
            username,
            displayName: name,
            roleId,
          });
          issued(receipt);
        } else {
          await api("identity/users", "POST", {
            username,
            displayName: name,
            roleId,
            additionalRoleIds: additional.map((r) => r.id),
            password,
          });
          done();
        }
      }}
    >
      {!record && (
        <Field label="Username">
          <input
            required
            minLength={3}
            maxLength={100}
            pattern="[a-zA-Z0-9._@\-]+"
            value={username}
            onChange={(e) => setUsername(e.target.value)}
            autoComplete="off"
          />
        </Field>
      )}
      <Field label="Display name">
        <input
          required
          maxLength={200}
          value={name}
          onChange={(e) => setName(e.target.value)}
        />
      </Field>
      {!record && !service && (
        <Field label="Initial password (at least 15 characters)">
          <input
            required
            minLength={15}
            maxLength={128}
            type="password"
            autoComplete="new-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </Field>
      )}
      <RolePicker
        value={roleId}
        change={setRoleId}
        service={service}
        additional={additional}
        changeAdditional={setAdditional}
      />
      {record && (
        <label className="flex gap-2">
          <input
            type="checkbox"
            checked={enabled}
            onChange={(e) => setEnabled(e.target.checked)}
          />
          Enabled
        </label>
      )}
    </MutationForm>
  );
}
function RoleForm({
  record,
  done,
  close,
}: {
  record?: Role;
  done: () => void;
  close: () => void;
}) {
  const [name, setName] = useState(record?.name || ""),
    [permissions, setPermissions] = useState<string[]>(
      record?.permissions || [],
    ),
    [available, setAvailable] = useState<string[]>([]),
    [templates, setTemplates] = useState<
      { name: string; permissions: string[] }[]
    >([]),
    [error, setError] = useState(""),
    [loaded, setLoaded] = useState(false);
  useEffect(() => {
    const c = new AbortController();
    Promise.all([
      api<string[]>("identity/permissions", "GET", undefined, c.signal),
      api<{ name: string; permissions: string[] }[]>(
        "identity/role-templates",
        "GET",
        undefined,
        c.signal,
      ),
    ])
      .then(([p, t]) => {
        setAvailable(p);
        setTemplates(t);
        setLoaded(true);
      })
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, []);
  return (
    <MutationForm
      title={record ? "Edit role" : "Create role"}
      close={close}
      save={async () => {
        if (!loaded) throw Error("Permission catalogue not available");
        await api(
          record ? "identity/roles/" + record.id : "identity/roles",
          record ? "PUT" : "POST",
          { name, permissions, ...(record ? { version: record.version } : {}) },
        );
        done();
      }}
    >
      {error && <ErrorState error={error} />}
      {!record && (
        <Field label="Role template (optional)">
          <select
            defaultValue=""
            onChange={(e) => {
              const item = templates.find((t) => t.name === e.target.value);
              if (item) {
                setName(item.name);
                setPermissions(item.permissions);
              }
            }}
          >
            <option value="">Custom role</option>
            {templates.map((t) => (
              <option key={t.name}>{t.name}</option>
            ))}
          </select>
        </Field>
      )}
      <Field label="Role name">
        <input
          required
          maxLength={100}
          value={name}
          onChange={(e) => setName(e.target.value)}
        />
      </Field>
      <fieldset className="grid gap-2 border border-line rounded-md p-3">
        <legend className="font-medium">Permissions</legend>
        <p className="text-xs text-muted">
          Engineering and advisory changes also require registry.read. A user
          can receive it through another role.
        </p>
        {permissions.includes("identity.manage") && (
          <p className="text-xs text-amber-900">
            Identity administrators can grant all permissions and manage other
            users.
          </p>
        )}
        {available.map((p) => (
          <label className="flex gap-2" key={p}>
            <input
              type="checkbox"
              checked={permissions.includes(p)}
              onChange={(e) =>
                setPermissions((x) =>
                  e.target.checked ? [...x, p] : x.filter((v) => v !== p),
                )
              }
            />
            {p}
          </label>
        ))}
      </fieldset>
    </MutationForm>
  );
}
function RecipientForm({
  record,
  close,
  done,
}: {
  record: Account;
  close: () => void;
  done: () => void;
}) {
  const [address, setAddress] = useState(""),
    [verified, setVerified] = useState(false),
    [version, setVersion] = useState(""),
    [error, setError] = useState("");
  useEffect(() => {
    const c = new AbortController();
    api<{ address: string | null; version: string }>(
      "email/recipients/" + record.id,
      "GET",
      undefined,
      c.signal,
    )
      .then((x) => {
        setAddress(x.address || "");
        setVersion(x.version);
      })
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [record.id]);
  return (
    <MutationForm
      title={"Verified recipient — " + record.displayName}
      close={close}
      save={async () => {
        if (!version) throw Error("Recipient record unavailable");
        await api("email/recipients/" + record.id, "PUT", {
          address: address.trim() || null,
          verified,
          version,
        });
        done();
      }}
    >
      {error && <ErrorState error={error} />}
      <Field label="Email address (clear to remove)">
        <input
          type="email"
          maxLength={254}
          value={address}
          onChange={(e) => {
            setAddress(e.target.value);
            setVerified(false);
          }}
        />
      </Field>
      <label className="flex gap-2 items-start">
        <input
          required={!!address}
          type="checkbox"
          checked={verified}
          onChange={(e) => setVerified(e.target.checked)}
        />
        I verified this recipient’s address and identity through an independent
        trusted channel.
      </label>
      <p className="text-xs text-muted">
        Changing a recipient invalidates outstanding recovery tokens.
      </p>
    </MutationForm>
  );
}

export default function Directory({
  module,
}: {
  module: "users" | "roles" | "services";
}) {
  const [selection, setSelection] = useState<Selection | null>(null),
    [record, setRecord] = useState<Account | Role | null>(null),
    [error, setError] = useState(""),
    [revision, setRevision] = useState(0),
    [secret, setSecret] = useState<Credential | null>(null),
    [notice, setNotice] = useState("");
  const service = module === "services",
    roles = module === "roles",
    title = service ? "Service accounts" : roles ? "Roles" : "Users",
    endpoint = "identity/" + module;
  useEffect(() => {
    if (!selection || selection.kind === "create") return;
    const c = new AbortController();
    api<Account | Role>(
      endpoint + "/" + selection.id,
      "GET",
      undefined,
      c.signal,
    )
      .then(setRecord)
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [selection, endpoint]);
  function choose(next: Selection) {
    document
      .querySelectorAll("details[open]")
      .forEach((x) => x.removeAttribute("open"));
    setRecord(null);
    setError("");
    setNotice("");
    setSelection(next);
  }
  function close() {
    setSelection(null);
    setRecord(null);
    setError("");
  }
  function done() {
    close();
    setRevision((x) => x + 1);
  }
  function issued(receipt: Credential) {
    done();
    setSecret(receipt);
  }
  function rowActions(x: Account | Role) {
    const label = "name" in x ? x.name : x.displayName;
    return (
      <>
        <IconButton
          label={"View " + label}
          click={() => choose({ kind: "view", id: x.id })}
        >
          <Eye size={16} />
        </IconButton>
        {!service && (
          <IconButton
            label={"Edit " + label}
            click={() => choose({ kind: "edit", id: x.id })}
          >
            <Pencil size={16} />
          </IconButton>
        )}
        {(!service || ("enabled" in x && x.enabled)) && (
          <IconButton
            label={(service ? "Disable " : "Delete ") + label}
            click={() => choose({ kind: "delete", id: x.id })}
          >
            <Trash2 size={16} />
          </IconButton>
        )}
        {!roles && (!service || ("enabled" in x && x.enabled)) && (
          <RowMenu label={"More actions for " + label}>
            {service ? (
              "enabled" in x &&
              x.enabled && (
                <button
                  className="btn"
                  onClick={() => choose({ kind: "rotate", id: x.id })}
                >
                  <RefreshCw size={15} />
                  Rotate credential
                </button>
              )
            ) : (
              <>
                {"enabled" in x && x.enabled && (
                  <>
                    <button
                      className="btn"
                      onClick={() => choose({ kind: "unlock", id: x.id })}
                    >
                      <Unlock size={15} />
                      Unlock account
                    </button>
                    <button
                      className="btn"
                      onClick={() => choose({ kind: "recovery", id: x.id })}
                    >
                      <KeyRound size={15} />
                      Issue recovery token
                    </button>
                    <button
                      className="btn"
                      onClick={() =>
                        choose({ kind: "emailRecovery", id: x.id })
                      }
                    >
                      <Mail size={15} />
                      Email recovery token
                    </button>
                  </>
                )}
                <button
                  className="btn"
                  onClick={() => choose({ kind: "recipient", id: x.id })}
                >
                  <Mail size={15} />
                  Verified email
                </button>
                <Link className="btn" href={"/sessions?userId=" + x.id}>
                  <Monitor size={15} />
                  View sessions
                </Link>
                <button
                  className="btn"
                  onClick={() => choose({ kind: "revoke", id: x.id })}
                >
                  Revoke all sessions
                </button>
              </>
            )}
          </RowMenu>
        )}
      </>
    );
  }
  const accountCols: Column<Account>[] = [
    { key: "username", label: "Username", sort: true, cell: (x) => x.username },
    {
      key: "displayName",
      label: "Display name",
      sort: true,
      cell: (x) => x.displayName,
    },
    {
      key: "roleName",
      label: service ? "Role" : "Roles",
      sort: true,
      cell: (x) => [x.roleName, ...x.additionalRoleNames].join(", "),
    },
    {
      key: "enabled",
      label: "Status",
      sort: true,
      cell: (x) => (
        <span className={x.enabled ? "text-emerald-800" : "text-muted"}>
          {x.enabled ? "Enabled" : "Disabled"}
        </span>
      ),
    },
    ...auditColumns<Account>(),
  ];
  const roleCols: Column<Role>[] = [
    { key: "name", label: "Role", sort: true, cell: (x) => x.name },
    {
      key: "permissions",
      label: "Permissions",
      cell: (x) => x.permissions.join(", ") || "None",
    },
    ...auditColumns<Role>(),
  ];
  function dialog(): ReactNode {
    if (!selection) return null;
    if (selection.kind === "create")
      return roles ? (
        <RoleForm done={done} close={close} />
      ) : (
        <UserForm done={done} close={close} service={service} issued={issued} />
      );
    if (error || !record)
      return (
        <Modal title={title} close={close}>
          {error ? (
            <ErrorState error={error} />
          ) : (
            <p role="status">Loading record…</p>
          )}
        </Modal>
      );
    const label = "name" in record ? record.name : record.displayName;
    if (selection.kind === "view")
      return (
        <Modal title={label} close={close}>
          <RecordDetails
            record={record}
            fields={
              "name" in record
                ? [
                    ["Name", record.name],
                    ["Permissions", record.permissions.join(", ") || "None"],
                  ]
                : [
                    ["Username", record.username],
                    ["Display name", record.displayName],
                    [
                      service ? "Role" : "Roles",
                      [record.roleName, ...record.additionalRoleNames].join(
                        ", ",
                      ),
                    ],
                    ["Status", record.enabled ? "Enabled" : "Disabled"],
                  ]
            }
          />
        </Modal>
      );
    if (selection.kind === "edit")
      return "name" in record ? (
        <RoleForm record={record} done={done} close={close} />
      ) : (
        <UserForm
          record={record}
          done={done}
          close={close}
          service={false}
          issued={issued}
        />
      );
    if (selection.kind === "recipient" && "username" in record)
      return <RecipientForm record={record} done={done} close={close} />;
    const prompts = {
      delete: (service ? "Disable " : "Delete ") + label + "?",
      unlock: "Unlock " + label + "?",
      rotate: "Rotate credential for " + label + "?",
      recovery: "Issue a one-time recovery token for " + label + "?",
      emailRecovery:
        "Send recovery token to the verified address for " + label + "?",
      recipient: "Update recipient",
      revoke: "Revoke all sessions for " + label + "?",
    };
    return (
      <MutationForm
        title={prompts[selection.kind]}
        close={close}
        label="Confirm"
        warning={["rotate", "delete", "revoke"].includes(selection.kind)}
        save={async () => {
          if (selection.kind === "delete")
            await api(
              endpoint + "/" + record.id + "?version=" + record.version,
              "DELETE",
            );
          if (selection.kind === "unlock")
            await api(endpoint + "/" + record.id + "/unlock", "POST", {
              version: record.version,
            });
          if (selection.kind === "rotate") {
            issued(
              await api<Credential>(
                endpoint + "/" + record.id + "/rotate",
                "POST",
                { version: record.version },
              ),
            );
            return;
          }
          if (selection.kind === "recovery") {
            issued(
              await api<Credential>(
                endpoint + "/" + record.id + "/recovery",
                "POST",
              ),
            );
            return;
          }
          if (selection.kind === "emailRecovery") {
            await api("email/recovery/" + record.id, "POST");
            setNotice(
              "Recovery message queued. Check Email for delivery status.",
            );
          }
          if (selection.kind === "revoke")
            await api(endpoint + "/" + record.id + "/sessions", "DELETE");
          done();
        }}
      >
        <p>{prompts[selection.kind]}</p>
        {selection.kind === "recovery" && (
          <p className="text-muted">
            First verify the user’s identity. Deliver the token only through a
            private, verified channel.
          </p>
        )}
      </MutationForm>
    );
  }
  return (
    <>
      <PageHeader title={title} create={() => choose({ kind: "create" })} />
      {notice && (
        <p role="status" className="panel p-3 mb-3 text-emerald-900">
          {notice}
        </p>
      )}
      {roles ? (
        <DataTable
          endpoint={endpoint}
          columns={roleCols}
          sort="name"
          actions={rowActions}
          revision={revision}
        />
      ) : (
        <DataTable
          endpoint={endpoint}
          columns={accountCols}
          sort="username"
          statuses={["enabled", "disabled"]}
          actions={rowActions}
          revision={revision}
        />
      )}
      {dialog()}
      {secret && (
        <SecretDialog
          title="One-time credential"
          token={secret.token}
          expires={secret.expiresAt}
          close={() => setSecret(null)}
        />
      )}
    </>
  );
}
