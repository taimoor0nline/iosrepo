"use client";
import { useState } from "react";
import { Eye, FolderPlus, Pencil } from "lucide-react";
import { api, type Audited } from "../lib/api";
import { DataTable, auditColumns, type Column } from "./DataTable";
import { MutationForm, PageMutationForm, RecordDetails } from "./Forms";
import { NewAccountFields, NewPasswordFields } from "./NewAccountFields";
import { Field, IconButton, Modal, PageHeader } from "./Ui";

interface Workspace extends Audited {
  organizationId: string;
  organizationName: string;
  organizationVersion: string;
  workspaceName: string;
}

type Selection =
  | { kind: "create"; parent?: Workspace }
  | { kind: "view" | "rename"; row: Workspace };

// Older catalog rows use an empty actor ID when the source did not record one.
function workspaceAudit(row: Workspace) {
  const unknown = "00000000-0000-0000-0000-000000000000";
  return {
    ...row,
    createdBy: row.createdBy === unknown ? "Unknown" : row.createdBy,
    updatedBy: row.updatedBy === unknown ? "Unknown" : row.updatedBy,
  };
}

const columns: Column<Workspace>[] = [
  {
    key: "organizationName",
    label: "Organization",
    sort: true,
    cell: (row) => row.organizationName,
  },
  {
    key: "workspaceName",
    label: "Workspace",
    sort: true,
    cell: (row) => row.workspaceName,
  },
  ...auditColumns<Workspace>().map((column) => ({
    ...column,
    cell: (row: Workspace) => column.cell(workspaceAudit(row), {}),
  })),
];

function Provision({
  commercial,
  parent,
  close,
  done,
}: {
  commercial: boolean;
  parent?: Workspace;
  close: () => void;
  done: () => void;
}) {
  const [organizationName, setOrganizationName] = useState(""),
    [workspaceName, setWorkspaceName] = useState(""),
    [organizationId, setOrganizationId] = useState(""),
    [workspaceId, setWorkspaceId] = useState(""),
    [username, setUsername] = useState(""),
    [displayName, setDisplayName] = useState(""),
    [password, setPassword] = useState(""),
    [confirmation, setConfirmation] = useState("");
  const uuid =
    "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
  async function save() {
    if (password !== confirmation) throw Error("Passwords must match.");
    await api(
      parent
        ? "platform/organizations/" + parent.organizationId + "/workspaces"
        : "platform/organizations",
      "POST",
      {
        ...(!parent && { organizationName: organizationName.trim() }),
        workspaceName: workspaceName.trim(),
        ...(commercial && !parent && { organizationId }),
        ...(commercial && { workspaceId }),
        username: username.trim(),
        displayName: displayName.trim(),
        password,
      },
    );
    done();
  }
  return (
    <PageMutationForm
      title={parent ? "Add workspace" : "Create organization"}
      close={close}
      save={save}
      label={parent ? "Add workspace" : "Create organization"}
    >
      {parent ? (
        <div className="break-words text-sm">
          <p className="text-muted">Organization</p>
          {parent.organizationName}
        </div>
      ) : (
        <Field label="Organization name">
          <input
            required
            maxLength={200}
            pattern=".*\S.*"
            value={organizationName}
            onChange={(e) => setOrganizationName(e.target.value)}
          />
        </Field>
      )}
      <Field label="Workspace name">
        <input
          required
          maxLength={200}
          pattern=".*\S.*"
          value={workspaceName}
          onChange={(e) => setWorkspaceName(e.target.value)}
        />
      </Field>
      {commercial && (
        <>
          <p className="md:col-span-2 text-sm text-muted">
            Use the AxonForge IDs from the approved CorePlatform mapping.
          </p>
          {!parent && (
            <Field label="Mapped organization ID">
              <input
                required
                pattern={uuid}
                title="Enter a UUID"
                value={organizationId}
                onChange={(e) => setOrganizationId(e.target.value)}
              />
            </Field>
          )}
          <Field label="Mapped workspace ID">
            <input
              required
              pattern={uuid}
              title="Enter a UUID"
              value={workspaceId}
              onChange={(e) => setWorkspaceId(e.target.value)}
            />
          </Field>
        </>
      )}
      <h2 className="md:col-span-2 font-semibold">
        First workspace administrator
      </h2>
      <NewAccountFields
        {...{ username, displayName, setUsername, setDisplayName }}
      />
      <NewPasswordFields
        {...{ password, confirmation, setPassword, setConfirmation }}
      />
    </PageMutationForm>
  );
}

function Rename({
  row,
  close,
  done,
}: {
  row: Workspace;
  close: () => void;
  done: () => void;
}) {
  const [name, setName] = useState(row.organizationName);
  return (
    <MutationForm
      title="Rename organization"
      close={close}
      save={async () => {
        await api("platform/organizations/" + row.organizationId, "PUT", {
          name: name.trim(),
          version: row.organizationVersion,
        });
        done();
      }}
    >
      <Field label="Organization name">
        <input
          required
          maxLength={200}
          pattern=".*\S.*"
          value={name}
          onChange={(e) => setName(e.target.value)}
        />
      </Field>
      <p className="text-sm text-muted">
        This changes the organization name across all its workspaces.
      </p>
    </MutationForm>
  );
}

export default function OrganizationAdmin({
  commercial,
}: {
  commercial: boolean;
}) {
  const [selection, setSelection] = useState<Selection | null>(null),
    [revision, setRevision] = useState(0);
  const close = () => setSelection(null);
  function done() {
    close();
    setRevision((n) => n + 1);
  }
  if (selection?.kind === "create")
    return (
      <Provision
        commercial={commercial}
        parent={selection.parent}
        done={done}
        close={close}
      />
    );
  return (
    <>
      <PageHeader
        title="Organizations"
        create={() => setSelection({ kind: "create" })}
      />
      <DataTable
        endpoint="platform/workspaces"
        columns={columns}
        sort="organizationName"
        actorNames={false}
        revision={revision}
        actions={(row) => (
          <>
            <IconButton
              label={"View " + row.workspaceName}
              click={() => setSelection({ kind: "view", row })}
            >
              <Eye size={16} />
            </IconButton>
            <IconButton
              label={"Rename " + row.organizationName}
              click={() => setSelection({ kind: "rename", row })}
            >
              <Pencil size={16} />
            </IconButton>
            <IconButton
              label={"Add workspace to " + row.organizationName}
              click={() => setSelection({ kind: "create", parent: row })}
            >
              <FolderPlus size={16} />
            </IconButton>
          </>
        )}
      />
      {selection?.kind === "view" && (
        <Modal title="Workspace details" close={close}>
          <RecordDetails
            record={workspaceAudit(selection.row)}
            actorNames={false}
            fields={[
              ["Organization", selection.row.organizationName],
              ["Organization ID", selection.row.organizationId],
              ["Workspace", selection.row.workspaceName],
            ]}
          />
        </Modal>
      )}
      {selection?.kind === "rename" && (
        <Rename row={selection.row} close={close} done={done} />
      )}
    </>
  );
}
