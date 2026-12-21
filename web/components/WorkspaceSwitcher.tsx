"use client";
import { useEffect, useState } from "react";
import { ChevronsUpDown, Link2, Unlink } from "lucide-react";
import { api } from "../lib/api";
import { MutationForm } from "./Forms";
import { ErrorState, Field, IconButton, Modal } from "./Ui";

type Membership = {
  id: string;
  organizationName: string;
  workspaceName: string;
  username: string;
  current: boolean;
  home: boolean;
};
type WorkspaceList = { canLink: boolean; items: Membership[] };
const path = "identity/workspaces";
const channelName = "axonforge-workspace";
function reloadProfile() {
  window.location.replace("/profile");
}

function LinkAccount({
  back,
  linked,
}: {
  back: () => void;
  linked: () => void;
}) {
  const [currentPassword, setCurrentPassword] = useState(""),
    [username, setUsername] = useState(""),
    [password, setPassword] = useState("");
  return (
    <MutationForm
      title="Link workspace"
      close={back}
      label="Link workspace"
      save={async () => {
        await api(path + "/link", "POST", {
          currentPassword,
          username: username.trim(),
          password,
        });
        linked();
      }}
    >
      <Field label="Current password">
        <input
          required
          type="password"
          autoComplete="section-home current-password"
          value={currentPassword}
          onChange={(event) => setCurrentPassword(event.target.value)}
        />
      </Field>
      <Field label="Other workspace username">
        <input
          required
          maxLength={100}
          autoComplete="section-target username"
          value={username}
          onChange={(event) => setUsername(event.target.value)}
        />
      </Field>
      <Field label="Other workspace password">
        <input
          required
          type="password"
          autoComplete="section-target current-password"
          value={password}
          onChange={(event) => setPassword(event.target.value)}
        />
      </Field>
    </MutationForm>
  );
}

export default function WorkspaceSwitcher({ eligible }: { eligible: boolean }) {
  const [list, setList] = useState<WorkspaceList>(),
    [error, setError] = useState(""),
    [request, setRequest] = useState(0),
    [dialog, setDialog] = useState<
      "list" | "link" | { action: "unlink" | "switch"; item: Membership }
    >();
  useEffect(() => {
    const channel =
      typeof BroadcastChannel === "function"
        ? new BroadcastChannel(channelName)
        : null;
    if (channel) channel.onmessage = reloadProfile;
    function restore(event: PageTransitionEvent) {
      if (event.persisted) reloadProfile();
    }
    window.addEventListener("pageshow", restore);
    return () => {
      channel?.close();
      window.removeEventListener("pageshow", restore);
    };
  }, []);
  useEffect(() => {
    if (!eligible) return;
    const controller = new AbortController();
    api<WorkspaceList>(path, "GET", undefined, controller.signal)
      .then((value) => {
        if (!controller.signal.aborted) setList(value);
      })
      .catch(() => {
        if (!controller.signal.aborted) setError("Unable to load workspaces.");
      });
    return () => controller.abort();
  }, [eligible, request]);

  function refresh() {
    setList(undefined);
    setError("");
    setRequest((n) => n + 1);
    setDialog("list");
  }
  function back() {
    setDialog("list");
  }
  const current = list?.items.find((item) => item.current);
  if (!eligible || (list && !current))
    return (
      <span className="font-medium text-muted truncate min-w-0">
        Workspace administration
      </span>
    );

  return (
    <>
      <button
        type="button"
        aria-haspopup="dialog"
        aria-label="Workspaces"
        title={
          current && current.organizationName + " / " + current.workspaceName
        }
        onClick={() => setDialog("list")}
        className="flex min-w-0 max-w-[60%] items-center gap-2 rounded-md text-left px-2 py-1 hover:bg-slate-100"
      >
        <span className="min-w-0">
          {current && (
            <span className="block truncate text-xs text-muted">
              {current.organizationName}
            </span>
          )}
          <span className="block truncate font-medium">
            {current?.workspaceName ?? "Workspaces"}
          </span>
        </span>
        <ChevronsUpDown className="shrink-0" size={16} />
      </button>
      {dialog === "list" && (
        <Modal title="Workspaces" close={() => setDialog(undefined)}>
          {error ? (
            <ErrorState error={error} retry={refresh} />
          ) : !list ? (
            <p role="status">Loading workspaces…</p>
          ) : (
            <>
              <ul className="divide-y divide-line">
                {list.items.map((item) => (
                  <li
                    key={item.id}
                    className="flex flex-wrap gap-2 items-center py-3"
                  >
                    <div className="flex-1 min-w-32 break-words">
                      <p className="text-xs text-muted">
                        {item.organizationName}
                      </p>
                      <p className="font-medium">{item.workspaceName}</p>
                      <p className="text-sm text-muted">
                        {item.username}
                        {item.home && " · Home"}
                      </p>
                    </div>
                    {item.current ? (
                      <span aria-current="true" className="text-muted text-sm">
                        Current
                      </span>
                    ) : (
                      <button
                        className="btn"
                        aria-label={"Switch to " + item.workspaceName}
                        onClick={() => setDialog({ action: "switch", item })}
                      >
                        Switch
                      </button>
                    )}
                    {list.canLink && !item.home && (
                      <IconButton
                        label={"Unlink " + item.workspaceName}
                        click={() => setDialog({ action: "unlink", item })}
                      >
                        <Unlink size={16} />
                      </IconButton>
                    )}
                  </li>
                ))}
              </ul>
              {list.canLink && (
                <button
                  className="btn btn-primary mt-3"
                  onClick={() => setDialog("link")}
                >
                  <Link2 size={16} /> Link workspace
                </button>
              )}
            </>
          )}
        </Modal>
      )}
      {dialog === "link" && <LinkAccount back={back} linked={refresh} />}
      {typeof dialog === "object" && (
        <MutationForm
          title={
            dialog.action === "switch" ? "Switch workspace" : "Unlink workspace"
          }
          label={dialog.action === "switch" ? "Switch" : "Unlink"}
          close={back}
          save={async () => {
            if (dialog.action === "unlink") {
              await api(path + "/" + dialog.item.id, "DELETE");
              refresh();
              return;
            }
            await api(path + "/switch", "POST", { id: dialog.item.id });
            if (typeof BroadcastChannel === "function") {
              const channel = new BroadcastChannel(channelName);
              channel.postMessage("changed");
              channel.close();
            }
            reloadProfile();
          }}
        >
          <div className="break-words">
            <p className="font-medium">
              {dialog.item.organizationName} / {dialog.item.workspaceName}
            </p>
            <p>{dialog.item.username}</p>
          </div>
          <p>
            {dialog.action === "switch"
              ? "All open tabs will switch workspaces. Unsaved changes will be lost."
              : "You will need both passwords to link this workspace again."}
          </p>
        </MutationForm>
      )}
    </>
  );
}
