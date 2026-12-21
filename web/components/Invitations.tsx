"use client";
import { useEffect, useState } from "react";
import { Ban, Eye, RefreshCw } from "lucide-react";
import { api, type Audited, type Page } from "../lib/api";
import { DataTable, auditColumns, timestamp, type Column } from "./DataTable";
import { MutationForm, RecordDetails, SecretDialog } from "./Forms";
import { NewAccountFields } from "./NewAccountFields";
import { useIdentity } from "./Shell";
import { ErrorState, Field, IconButton, Modal, PageHeader } from "./Ui";

const endpoint = "identity/invitations";
const statuses = ["pending", "accepted", "revoked", "expired"];

interface Invitation extends Audited {
  username: string;
  displayName: string;
  roleName: string;
  status: string;
  expiresAt: string;
}
interface Options extends Page<{ id: string; name: string }> {
  used: number;
  limit: number | null;
  source: "local" | "coreplatform" | "unlimited";
}
interface Receipt {
  token: string;
  expiresAt: string;
}
type Selection =
  | { kind: "create" }
  | { kind: "view" | "revoke"; row: Invitation }
  | { kind: "issued"; link: string; expires: string };

const columns: Column<Invitation>[] = [
  {
    key: "username",
    label: "Username",
    sort: true,
    cell: (row) => row.username,
  },
  {
    key: "displayName",
    label: "Display name",
    sort: true,
    cell: (row) => row.displayName,
  },
  { key: "roleName", label: "Role", sort: true, cell: (row) => row.roleName },
  {
    key: "status",
    label: "Status",
    sort: true,
    cell: (row) => <span className="capitalize">{row.status}</span>,
  },
  {
    key: "expiresAt",
    label: "Expires",
    sort: true,
    cell: (row) => timestamp(row.expiresAt),
  },
  ...auditColumns<Invitation>(),
];

function useOptions(search: string, page: number, revision: number) {
  const [state, setState] = useState<{
      query: string;
      data?: Options;
      error?: string;
    }>(),
    [retry, setRetry] = useState(0);
  const query = new URLSearchParams({
    search,
    page: String(page),
    pageSize: "25",
  }).toString();
  useEffect(() => {
    const abort = new AbortController();
    const timer = setTimeout(
      () => {
        api<Options>(
          endpoint + "/options?" + query,
          "GET",
          undefined,
          abort.signal,
        )
          .then((result) => {
            if (abort.signal.aborted) return;
            setState({ query, data: result });
          })
          .catch((e) => {
            if (abort.signal.aborted) return;
            setState({ query, error: e.message });
          });
      },
      search ? 200 : 0,
    );
    return () => {
      clearTimeout(timer);
      abort.abort();
    };
  }, [query, search, retry, revision]);
  return {
    ...(state?.query === query ? state : {}),
    retry: () => setRetry((n) => n + 1),
  };
}

function full(options: Options) {
  return options.limit !== null && options.used >= options.limit;
}

function Seats({ options }: { options: Options }) {
  const source = {
    local: "Local plan",
    coreplatform: "CorePlatform",
    unlimited: "Unlimited",
  }[options.source];
  return (
    <p className="text-sm text-muted" role="status">
      {options.limit === null
        ? options.used + " seats used"
        : options.used + " of " + options.limit + " seats used"}{" "}
      · {source}
      {full(options) && " · No seats available"}
    </p>
  );
}

function CreateInvitation({
  close,
  issued,
}: {
  close: () => void;
  issued: (receipt: Receipt) => void;
}) {
  const [username, setUsername] = useState(""),
    [displayName, setDisplayName] = useState(""),
    [roleId, setRoleId] = useState(""),
    [search, setSearch] = useState(""),
    [page, setPage] = useState(1);
  const { data, error } = useOptions(search, page, 0);
  function changePage(next: number) {
    setPage(next);
    setRoleId("");
  }
  return (
    <MutationForm
      title="Create invitation"
      label="Create link"
      close={close}
      save={async () => {
        if (data && full(data)) throw Error("No seats available.");
        if (!data?.items.some((role) => role.id === roleId))
          throw Error("Select an available role.");
        issued(
          await api<Receipt>(endpoint, "POST", {
            username: username.trim(),
            displayName: displayName.trim(),
            roleId,
          }),
        );
      }}
    >
      <NewAccountFields
        {...{ username, displayName, setUsername, setDisplayName }}
      />
      <Field label="Search roles">
        <input
          maxLength={100}
          value={search}
          onChange={(e) => {
            setSearch(e.target.value);
            changePage(1);
          }}
        />
      </Field>
      <Field label="Role">
        <select
          required
          value={roleId}
          onChange={(e) => setRoleId(e.target.value)}
        >
          <option value="">
            {!data
              ? "Loading roles…"
              : data.items.length === 0
                ? "No available roles"
                : "Select role"}
          </option>
          {data?.items.map((role) => (
            <option key={role.id} value={role.id}>
              {role.name}
            </option>
          ))}
        </select>
      </Field>
      {error && <ErrorState error={error} />}
      {data && data.totalCount > data.pageSize && (
        <div className="flex items-center justify-between gap-2">
          <button
            type="button"
            className="btn"
            onClick={() => changePage(page - 1)}
            disabled={page === 1}
          >
            Previous
          </button>
          <span>
            {page} of {Math.ceil(data.totalCount / data.pageSize)}
          </span>
          <button
            type="button"
            className="btn"
            onClick={() => changePage(page + 1)}
            disabled={page * data.pageSize >= data.totalCount}
          >
            Next
          </button>
        </div>
      )}
      {data && <Seats options={data} />}
      <p className="text-sm text-muted">
        Share the username and one-time link privately. A seat is assigned when
        the recipient accepts.
      </p>
    </MutationForm>
  );
}

export default function Invitations() {
  const me = useIdentity();
  const actorNames = me.permissions.includes("identity.manage");
  const [selection, setSelection] = useState<Selection | null>(null),
    [revision, setRevision] = useState(0);
  const { data, error, retry } = useOptions("", 1, revision);
  const close = () => setSelection(null);

  return (
    <>
      <PageHeader
        title="Invitations"
        create={
          data && !full(data)
            ? () => setSelection({ kind: "create" })
            : undefined
        }
      />
      <div className="mb-4 flex flex-wrap gap-2 items-center justify-between">
        {error && <ErrorState error={error} retry={retry} />}
        {data && (
          <div className="flex items-center gap-2">
            <Seats options={data} />
            <IconButton label="Refresh seats" click={retry}>
              <RefreshCw size={16} />
            </IconButton>
          </div>
        )}
        {!actorNames && (
          <p className="text-sm text-muted">
            Only invitations you issued are shown.
          </p>
        )}
      </div>
      <DataTable
        endpoint={endpoint}
        columns={columns}
        sort="username"
        statuses={statuses}
        revision={revision}
        actorNames={actorNames}
        actions={(row) => (
          <>
            <IconButton
              label={"View " + row.username}
              click={() => setSelection({ kind: "view", row })}
            >
              <Eye size={16} />
            </IconButton>
            {row.status === "pending" && (
              <IconButton
                label={"Revoke " + row.username}
                click={() => setSelection({ kind: "revoke", row })}
              >
                <Ban size={16} />
              </IconButton>
            )}
          </>
        )}
      />
      {selection?.kind === "create" && (
        <CreateInvitation
          close={close}
          issued={({ token, expiresAt }) => {
            setSelection({
              kind: "issued",
              link: window.location.origin + "/invite#" + token,
              expires: expiresAt,
            });
            setRevision((n) => n + 1);
          }}
        />
      )}
      {selection?.kind === "issued" && (
        <SecretDialog
          title="Invitation link"
          token={selection.link}
          expires={selection.expires}
          close={close}
        />
      )}
      {selection?.kind === "view" && (
        <Modal title="Invitation details" close={close}>
          <RecordDetails
            record={selection.row}
            actorNames={actorNames}
            fields={[
              ["Username", selection.row.username],
              ["Display name", selection.row.displayName],
              ["Role", selection.row.roleName],
              ["Status", selection.row.status],
              ["Expires", timestamp(selection.row.expiresAt)],
            ]}
          />
        </Modal>
      )}
      {selection?.kind === "revoke" && (
        <MutationForm
          title="Revoke invitation"
          label="Revoke"
          close={close}
          save={async () => {
            await api(endpoint + "/" + selection.row.id + "/revoke", "POST", {
              version: selection.row.version,
            });
            close();
            setRevision((n) => n + 1);
          }}
        >
          <p className="break-words">
            Revoke the invitation for <strong>{selection.row.username}</strong>?
            The link will stop working immediately.
          </p>
        </MutationForm>
      )}
    </>
  );
}
