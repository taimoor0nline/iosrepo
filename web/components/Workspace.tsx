"use client";
import CaptureUsage from "./CaptureUsage";
import CommercialDelivery from "./CommercialDelivery";
import { useEffect, useState } from "react";
import { Eye, Pencil, Trash2, RefreshCw } from "lucide-react";
import { api, type Audited, type Page } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import {
  PageHeader,
  Field,
  Modal,
  Details,
  ErrorState,
  IconButton,
} from "./Ui";
import { MutationForm, PageMutationForm, RecordDetails } from "./Forms";
import { SiteAssetPicker } from "./SiteAssetPicker";

export const catalog = {
  teams: { title: "Teams" },
  customers: { title: "Customers" },
  sites: {
    title: "Sites",
    parent: "customers",
    parentLabel: "Customer (optional)",
  },
  locations: { title: "Locations", parent: "sites", parentLabel: "Site" },
  partners: { title: "Service partners" },
  "team-members": {
    title: "Team memberships",
    parent: "teams",
    parentLabel: "Team",
    account: true,
  },
  "partner-accounts": {
    title: "Restricted accounts",
    parent: "partners",
    parentLabel: "Service partner",
    account: true,
    permanent: true,
  },
  "partner-sites": {
    title: "Site and asset grants",
    parent: "partner-accounts",
    parentLabel: "Restricted account",
    site: true,
  },
  "core-bindings": {
    title: "CorePlatform bindings",
    account: true,
    core: true,
  },
} as const;
export type CatalogResource = keyof typeof catalog;
type CatalogConfig = {
  title: string;
  parent?: string;
  parentLabel?: string;
  account?: boolean;
  site?: boolean;
  permanent?: boolean;
  core?: boolean;
};
type Row = Audited & {
  code: string;
  name: string;
  parentId?: string | null;
  parentName?: string | null;
  accountId?: string | null;
  siteId?: string | null;
  assetIds?: string[] | null;
};
type Context = {
  organizationId: string;
  organizationName: string;
  workspaceId: string;
  workspaceName: string;
  corePlatformMapped: boolean;
  version: string;
};
export function WorkspaceContext() {
  const [data, setData] = useState<Context | null>(null);
  const [error, setError] = useState("");
  const [edit, setEdit] = useState(false),
    [name, setName] = useState("");
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    const c = new AbortController();
    api<Context>("workspace/context", "GET", undefined, c.signal)
      .then(setData)
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [revision]);
  return (
    <>
      <PageHeader title="Workspace" />
      {error && <ErrorState error={error} />}
      {data ? (
        <div className="panel p-5 max-w-3xl">
          <div className="flex justify-between items-start mb-4">
            <h2 className="font-semibold">Current scope</h2>
            <IconButton
              label="Edit workspace name"
              click={() => {
                setName(data.workspaceName);
                setEdit(true);
              }}
            >
              <Pencil size={16} />
            </IconButton>
          </div>
          <Details
            values={[
              ["Organization", data.organizationName],
              ["Organization ID", data.organizationId],
              ["Workspace", data.workspaceName],
              ["Workspace ID", data.workspaceId],
              [
                "CorePlatform",
                data.corePlatformMapped ? "Mapped" : "Standalone",
              ],
            ]}
          />
          <p className="text-xs text-muted mt-4">
            Additional organizations and workspaces are provisioned by the
            deployment administrator. Sign in with an account assigned to the
            required workspace.
          </p>
        </div>
      ) : (
        !error && <p role="status">Loading workspace…</p>
      )}
      {data && (
        <>
          <CommercialPanel />
          <CaptureUsage />
          <CommercialDelivery />
        </>
      )}
      {edit && data && (
        <MutationForm
          title="Edit workspace name"
          close={() => setEdit(false)}
          save={async () => {
            await api("workspace/context", "PUT", {
              name,
              version: data.version,
            });
            setEdit(false);
            setRevision((x) => x + 1);
          }}
        >
          <Field label="Workspace name">
            <input
              required
              maxLength={200}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </Field>
        </MutationForm>
      )}
    </>
  );
}
type CommercialStatus = {
  state: string;
  featureCode: string | null;
  subscriptionStatus: string | null;
  ceiling: number | null;
  verifiedAt: string | null;
  expiresAt: string | null;
};
function CommercialPanel() {
  const [status, setStatus] = useState<CommercialStatus | null>(null);
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);
  const [expired, setExpired] = useState(false);
  useEffect(() => {
    const c = new AbortController();
    api<CommercialStatus>(
      "workspace/commercial-status",
      "GET",
      undefined,
      c.signal,
    )
      .then((result) => {
        if (!c.signal.aborted) setStatus(result);
      })
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, [revision]);
  useEffect(() => {
    if (!status?.expiresAt) return;
    const t = setTimeout(
      () => setExpired(true),
      Math.max(0, Date.parse(status.expiresAt) - Date.now()),
    );
    return () => clearTimeout(t);
  }, [status]);
  const labels: Record<string, string> = {
    disabled: "Disabled (standalone)",
    unmapped: "Workspace not mapped",
    unavailable: "Verification unavailable",
    inactive: "Tenant inactive",
    "not-entitled": "Feature not entitled",
    active: "Entitled",
  };
  return (
    <section className="panel p-5 max-w-3xl mt-4">
      <div className="flex justify-between items-center mb-4">
        <h2 className="font-semibold">CorePlatform subscription</h2>
        <IconButton
          label="Refresh subscription status"
          click={() => {
            setStatus(null);
            setError("");
            setExpired(false);
            setRevision((x) => x + 1);
          }}
        >
          <RefreshCw size={16} />
        </IconButton>
      </div>
      {error ? (
        <ErrorState error={error} />
      ) : status ? (
        <Details
          values={[
            [
              "Status",
              expired
                ? "Verification expired — refresh"
                : (labels[status.state] ?? "Unknown"),
            ],
            ["Feature", status.featureCode ?? "—"],
            [
              "Subscription",
              expired ? "—" : (status.subscriptionStatus ?? "—"),
            ],
            ["Feature ceiling", expired ? "—" : (status.ceiling ?? "—")],
            [
              "Last verified",
              status.verifiedAt ? timestamp(status.verifiedAt) : "—",
            ],
            [
              "Valid until",
              status.expiresAt ? timestamp(status.expiresAt) : "—",
            ],
          ]}
        />
      ) : (
        <p role="status">Checking subscription…</p>
      )}
    </section>
  );
}
export function Lookup({
  endpoint,
  label,
  value,
  change,
  optional = false,
  current,
  status,
  showUnit = false,
}: {
  endpoint: string;
  label: string;
  value: string;
  change: (s: string) => void;
  optional?: boolean;
  current?: string | null;
  status?: string;
  showUnit?: boolean;
}) {
  const [search, setSearch] = useState(""),
    [rows, setRows] = useState<
      {
        id: string;
        name?: string;
        displayName?: string;
        username?: string;
        code?: string;
        parentName?: string | null;
        unit?: string;
      }[]
    >([]),
    [error, setError] = useState("");
  useEffect(() => {
    const c = new AbortController();
    const timer = setTimeout(
      () =>
        api<Page<(typeof rows)[number]>>(
          endpoint +
            (endpoint.includes("?") ? "&" : "?") +
            "pageSize=25&search=" +
            encodeURIComponent(search) +
            (status ? "&status=" + encodeURIComponent(status) : ""),
          "GET",
          undefined,
          c.signal,
        )
          .then((p) => {
            setRows(p.items);
            setError("");
          })
          .catch((e) => {
            if (!c.signal.aborted) setError(e.message);
          }),
      180,
    );
    return () => {
      clearTimeout(timer);
      c.abort();
    };
  }, [endpoint, search, status]);
  return (
    <div className="grid gap-1">
      <Field label={"Find " + label.toLowerCase()}>
        <input
          value={search}
          maxLength={100}
          onChange={(e) => setSearch(e.target.value)}
        />
      </Field>
      <Field label={label}>
        <select
          aria-label={label}
          required={!optional}
          value={value}
          onChange={(e) => change(e.target.value)}
        >
          <option value="">{optional ? "None" : "Select…"}</option>
          {value && !rows.some((r) => r.id === value) && (
            <option value={value}>{current || value}</option>
          )}
          {rows.map((r) => (
            <option key={r.id} value={r.id}>
              {r.displayName || r.name || r.id}
              {endpoint === "identity/users" && r.username
                ? " (" + r.username + ")"
                : ""}
              {endpoint === "workspace/partner-accounts" && r.code
                ? " (" + r.code + ")"
                : ""}
              {r.parentName
                ? " — " + r.parentName
                : r.code
                  ? " (" + r.code + ")"
                  : ""}
              {showUnit && r.unit ? " — " + r.unit : ""}
            </option>
          ))}
        </select>
      </Field>
      {error && <ErrorState error={error} />}
    </div>
  );
}
function grantSummary(row: Row) {
  if (!row.assetIds) return "All current and future assets";
  if (!row.assetIds.length) return "No assets";
  return row.assetIds.length === 1
    ? "1 selected asset"
    : row.assetIds.length + " selected assets";
}

function SiteGrantEditor({
  row,
  close,
  done,
}: {
  row?: Row;
  close: () => void;
  done: () => void;
}) {
  const [parentId, setParent] = useState(row?.parentId || "");
  const [siteId, setSite] = useState(row?.siteId || "");
  const [restricted, setRestricted] = useState(!row || row.assetIds != null);
  const [assets, setAssets] = useState<string[]>(row?.assetIds || []);
  return (
    <PageMutationForm
      title={row ? "Edit site and asset grant" : "Create site and asset grant"}
      close={close}
      save={async () => {
        await api(
          "workspace/partner-sites" + (row ? "/" + row.id : ""),
          row ? "PUT" : "POST",
          {
            parentId,
            siteId,
            version: row?.version,
            restrictAssets: restricted,
            assetIds: restricted ? assets : null,
          },
        );
        done();
      }}
    >
      {row ? (
        <div className="md:col-span-2">
          <Details
            values={[
              ["Restricted account", row.parentName || "—"],
              ["Site", row.name + " (" + row.code + ")"],
            ]}
          />
        </div>
      ) : (
        <>
          <Lookup
            endpoint="workspace/partner-accounts"
            label="Restricted account"
            value={parentId}
            change={setParent}
          />
          <Lookup
            endpoint="workspace/sites"
            label="Site"
            value={siteId}
            change={(id) => {
              setSite(id);
              setAssets([]);
              setRestricted(true);
            }}
          />
        </>
      )}
      <div className="md:col-span-2">
        <Field label="Asset access">
          <select
            aria-label="Asset access"
            value={restricted ? "selected" : "all"}
            onChange={(e) => setRestricted(e.target.value === "selected")}
          >
            <option value="selected">Only selected assets</option>
            <option value="all">
              All current and future assets at this site
            </option>
          </select>
        </Field>
      </div>
      {restricted && siteId && (
        <SiteAssetPicker
          key={siteId}
          site={siteId}
          selected={assets}
          change={setAssets}
        />
      )}
      {!restricted && (
        <p className="text-sm md:col-span-2">
          This grants read access to every asset at the site, including any
          added later.
        </p>
      )}
    </PageMutationForm>
  );
}

export function WorkspaceCatalog({ resource }: { resource: CatalogResource }) {
  const config: CatalogConfig = catalog[resource],
    endpoint = "workspace/" + resource;
  const association = !!(config.account || config.site);
  const [coreMapped, setCoreMapped] = useState(false);
  const [contextError, setContextError] = useState("");
  useEffect(() => {
    if (!config.core) return;
    const c = new AbortController();
    api<Context>("workspace/context", "GET", undefined, c.signal)
      .then((x) => setCoreMapped(x.corePlatformMapped))
      .catch((e) => {
        if (!c.signal.aborted) setContextError(e.message);
      });
    return () => c.abort();
  }, [config.core]);
  const [selection, select] = useState<{
    kind: "create" | "edit" | "view" | "delete";
    row?: Row;
  } | null>(null);
  const [revision, setRevision] = useState(0);
  const [code, setCode] = useState(""),
    [name, setName] = useState(""),
    [parentId, setParent] = useState(""),
    [accountId, setAccount] = useState(""),
    [internal, setInternal] = useState(false);
  function open(kind: "create" | "edit" | "view" | "delete", row?: Row) {
    setCode(row?.code || "");
    setName(row?.name || "");
    setParent(row?.parentId || "");
    setAccount(row?.accountId || "");
    setInternal(false);
    select({ kind, row });
  }
  function done() {
    select(null);
    setRevision((x) => x + 1);
  }
  const cols: Column<Row>[] = [
    ...(!association || config.core || config.permanent || config.site
      ? [
          {
            key: "code",
            label: config.core
              ? "Tenant public ID"
              : config.permanent
                ? "Username"
                : "Code",
            sort: true,
            cell: (x: Row) => x.code,
          },
        ]
      : []),
    {
      key: "name",
      label: config.core
        ? "Key public ID"
        : config.account
          ? "Account"
          : config.site
            ? "Site"
            : "Name",
      sort: true,
      cell: (x) => x.name,
    },
    ...(config.parent || config.core
      ? [
          {
            key: "parentName",
            label: config.core
              ? "Service account"
              : config.permanent
                ? "Affiliation"
                : config.parentLabel!.replace(" (optional)", ""),
            sort: true,
            cell: (x: Row) => x.parentName || "—",
          },
        ]
      : []),
    ...(config.site
      ? [{ key: "assetIds", label: "Asset access", cell: grantSummary }]
      : []),
    ...auditColumns<Row>(),
  ];
  const row = selection?.row;
  if (
    config.site &&
    (selection?.kind === "create" || selection?.kind === "edit")
  )
    return <SiteGrantEditor row={row} close={() => select(null)} done={done} />;
  return (
    <>
      <PageHeader
        title={config.title}
        create={!config.core || coreMapped ? () => open("create") : undefined}
      />
      {contextError && <ErrorState error={contextError} />}
      {config.core && !coreMapped && !contextError && (
        <p className="text-sm text-muted mb-3">
          No deployment-managed CorePlatform mapping is enabled for this
          workspace.
        </p>
      )}
      {config.core && coreMapped && (
        <p className="text-sm text-muted mb-3">
          Bind a public key ID to a local read-only service account. Never enter
          the secret API key here.
        </p>
      )}
      {config.permanent && (
        <p className="text-sm text-muted mb-3">
          Internal staff and service partners listed here have read-only access
          to assigned assets. Manage their access in Site and asset grants.
          Disable or retire the user in Users to stop access.
        </p>
      )}
      <DataTable
        endpoint={endpoint}
        columns={cols}
        sort="name"
        revision={revision}
        actions={(x) => (
          <>
            <IconButton label={"View " + x.name} click={() => open("view", x)}>
              <Eye size={16} />
            </IconButton>
            {(!association || config.site) && (
              <IconButton
                label={"Edit " + x.name}
                click={() => open("edit", x)}
              >
                <Pencil size={16} />
              </IconButton>
            )}
            {!config.permanent && (
              <IconButton
                label={"Delete " + x.name}
                click={() => open("delete", x)}
              >
                <Trash2 size={16} />
              </IconButton>
            )}
          </>
        )}
      />
      {selection?.kind === "view" && row && (
        <Modal title={row.name} close={() => select(null)}>
          <RecordDetails
            record={row}
            fields={[
              ...(!association || config.core || config.permanent || config.site
                ? [
                    [
                      config.core
                        ? "Tenant public ID"
                        : config.permanent
                          ? "Username"
                          : "Code",
                      row.code,
                    ] as [string, string],
                  ]
                : []),
              [config.core ? "Key public ID" : "Name", row.name],
              ...(config.site
                ? [["Asset access", grantSummary(row)] as [string, string]]
                : []),
              ...(config.parent || config.core
                ? [
                    [
                      config.core
                        ? "Service account"
                        : config.permanent
                          ? "Affiliation"
                          : config.parentLabel!,
                      row.parentName || "—",
                    ] as [string, string],
                  ]
                : []),
            ]}
          />
        </Modal>
      )}
      {(selection?.kind === "create" || selection?.kind === "edit") && (
        <MutationForm
          title={
            (selection.kind === "create" ? "Create " : "Edit ") +
            config.title.toLowerCase()
          }
          close={() => select(null)}
          save={async () => {
            const body = {
              code: association ? undefined : code,
              name: association ? undefined : name,
              parentId: parentId || null,
              accountId: accountId || null,
              internalAccount: config.permanent ? internal : undefined,
              version: row?.version,
              tenantPublicId: config.core ? code : undefined,
              keyPublicId: config.core ? name : undefined,
            };
            await api(
              endpoint + (row ? "/" + row.id : ""),
              row ? "PUT" : "POST",
              body,
            );
            done();
          }}
        >
          {(!association || config.core) && (
            <>
              <Field label={config.core ? "Tenant public ID" : "Code"}>
                <input
                  required
                  maxLength={config.core ? 128 : 64}
                  value={code}
                  onChange={(e) => setCode(e.target.value)}
                />
              </Field>
              <Field label={config.core ? "Key public ID" : "Name"}>
                <input
                  required
                  maxLength={config.core ? 128 : 200}
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                />
              </Field>
            </>
          )}
          {config.permanent && (
            <>
              <p className="text-sm">
                This permanently limits the user to read-only asset access and
                removes other role privileges. Until you add a site grant, they
                will see no assets.
              </p>
              <Field label="Account type">
                <select
                  aria-label="Account type"
                  value={internal ? "staff" : "partner"}
                  onChange={(e) => {
                    setInternal(e.target.value === "staff");
                    setParent("");
                  }}
                >
                  <option value="partner">Service partner</option>
                  <option value="staff">Internal staff</option>
                </select>
              </Field>
            </>
          )}
          {config.parent && !internal && (
            <Lookup
              endpoint={"workspace/" + config.parent}
              label={config.parentLabel!}
              value={parentId}
              change={setParent}
              optional={resource === "sites"}
              current={row?.parentName}
            />
          )}
          {config.account && (
            <Lookup
              endpoint={config.core ? "identity/services" : "identity/users"}
              label={config.core ? "Service account" : "User"}
              value={accountId}
              change={setAccount}
            />
          )}
        </MutationForm>
      )}
      {selection?.kind === "delete" && row && (
        <MutationForm
          title={"Delete " + row.name + "?"}
          label="Confirm"
          close={() => select(null)}
          save={async () => {
            await api(
              endpoint +
                "/" +
                row.id +
                "?version=" +
                encodeURIComponent(row.version),
              "DELETE",
            );
            done();
          }}
        >
          <p>
            Delete this record? Referenced records cannot be removed until their
            dependent assignments are resolved.
          </p>
        </MutationForm>
      )}
    </>
  );
}
