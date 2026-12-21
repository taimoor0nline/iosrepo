"use client";
import { useState, useEffect, type FormEvent, type ReactNode } from "react";
import { api, type Page, type Role, type Audited } from "../lib/api";
import {
  Modal,
  FormActions,
  ErrorState,
  Field,
  Details,
  PageHeader,
} from "./Ui";
import { timestamp } from "./DataTable";
export function MutationForm({
  title,
  children,
  close,
  save,
  label = "Save",
  warning = false,
  locale = "en",
}: {
  title: string;
  children: ReactNode;
  close: () => void;
  save: () => Promise<void>;
  label?: string;
  warning?: boolean;
  locale?: "en" | "ar";
}) {
  const [busy, setBusy] = useState(false),
    [error, setError] = useState(""),
    [dirty, setDirty] = useState(false);
  function cancel() {
    const prompt =
      locale === "ar"
        ? "هل تريد تجاهل التغييرات غير المحفوظة؟"
        : "Discard unsaved changes?";
    if (!dirty || window.confirm(prompt)) close();
  }
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await save();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <Modal title={title} close={cancel} busy={busy} locale={locale}>
      <form
        onSubmit={submit}
        onChange={() => setDirty(true)}
        className="grid gap-4"
      >
        {error && <ErrorState error={error} />}
        <fieldset disabled={busy} className="grid gap-4">
          {children}
        </fieldset>
        {warning && (
          <p className="text-red-800 text-xs">
            This action may revoke existing credentials.
          </p>
        )}
        <FormActions close={cancel} busy={busy} label={label} locale={locale} />
      </form>
    </Modal>
  );
}
export function PageMutationForm({
  title,
  children,
  close,
  save,
  label = "Save",
}: {
  title: string;
  children: ReactNode;
  close: () => void;
  save: () => Promise<void>;
  label?: string;
}) {
  const [busy, setBusy] = useState(false),
    [dirty, setDirty] = useState(false),
    [error, setError] = useState("");
  function cancel() {
    if (!dirty || window.confirm("Discard unsaved changes?")) close();
  }
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await save();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <PageHeader title={title} />
      <form
        className="panel p-5 max-w-4xl grid gap-4"
        onChange={() => setDirty(true)}
        onSubmit={submit}
      >
        {error && <ErrorState error={error} />}
        <fieldset disabled={busy} className="grid md:grid-cols-2 gap-4">
          {children}
        </fieldset>
        <FormActions close={cancel} busy={busy} label={label} />
      </form>
    </>
  );
}
export function RolePicker({
  value,
  change,
  service = false,
  additional = [],
  changeAdditional,
}: {
  value: string;
  change: (id: string) => void;
  service?: boolean;
  additional?: Pick<Role, "id" | "name">[];
  changeAdditional?: (roles: Pick<Role, "id" | "name">[]) => void;
}) {
  const [search, setSearch] = useState(""),
    [roles, setRoles] = useState<Role[]>([]),
    [selected, setSelected] = useState<Role | null>(null),
    [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    const t = setTimeout(
      () =>
        api<Page<Role>>(
          "identity/roles?pageSize=25&search=" + encodeURIComponent(search),
          "GET",
          undefined,
          controller.signal,
        )
          .then((p) => {
            setRoles(p.items);
            setError("");
          })
          .catch((e) => {
            if (!controller.signal.aborted) setError(e.message);
          }),
      200,
    );
    return () => {
      clearTimeout(t);
      controller.abort();
    };
  }, [search]);
  useEffect(() => {
    if (!value) return;
    const c = new AbortController();
    api<Role>("identity/roles/" + value, "GET", undefined, c.signal)
      .then(setSelected)
      .catch(() => {});
    return () => c.abort();
  }, [value]);
  const list = (
    selected?.id === value && !roles.some((r) => r.id === value)
      ? [selected, ...roles]
      : roles
  ).filter(
    (r) =>
      !service ||
      r.permissions.every(
        (p) => p === "registry.read" || p === "kinematics.use",
      ),
  );
  return (
    <div className="grid gap-2">
      <Field label="Search roles">
        <input
          value={search}
          maxLength={100}
          onChange={(e) => setSearch(e.target.value)}
        />
      </Field>
      <Field label="Role">
        <select required value={value} onChange={(e) => change(e.target.value)}>
          <option value="">Select role</option>
          {value && !list.some((r) => r.id === value) && (
            <option value={value}>{value}</option>
          )}
          {list.map((r) => (
            <option
              key={r.id}
              value={r.id}
              disabled={additional.some((item) => item.id === r.id)}
            >
              {r.name}
            </option>
          ))}
        </select>
      </Field>
      {!service && changeAdditional && (
        <>
          <Field label="Additional role">
            <select
              value=""
              disabled={!value || additional.length >= 31}
              onChange={(e) => {
                const role = roles.find((item) => item.id === e.target.value);
                if (role)
                  changeAdditional([
                    ...additional,
                    { id: role.id, name: role.name },
                  ]);
              }}
            >
              <option value="">Add a role (optional)</option>
              {roles
                .filter(
                  (item) =>
                    item.id !== value &&
                    !additional.some((x) => x.id === item.id),
                )
                .map((item) => (
                  <option key={item.id} value={item.id}>
                    {item.name}
                  </option>
                ))}
            </select>
          </Field>
          <p className="text-xs text-muted">
            Permissions combine across roles in this workspace. Uncheck an
            additional role to remove it.
          </p>
          {additional.length > 0 && (
            <fieldset className="grid gap-2">
              <legend className="font-medium">
                Additional roles ({additional.length})
              </legend>
              {additional.map((role) => (
                <label className="flex gap-2" key={role.id}>
                  <input
                    type="checkbox"
                    checked
                    onChange={() =>
                      changeAdditional(
                        additional.filter((item) => item.id !== role.id),
                      )
                    }
                  />
                  {role.name}
                </label>
              ))}
            </fieldset>
          )}
        </>
      )}
      {error && <ErrorState error={error} />}
    </div>
  );
}
export function RecordDetails({
  record,
  fields,
  actorNames = true,
}: {
  record: Audited;
  fields: [string, ReactNode][];
  actorNames?: boolean;
}) {
  const [names, setNames] = useState<Record<string, string>>({});
  useEffect(() => {
    if (!actorNames) return;
    const ids = [record.createdBy, record.updatedBy].filter(
      (id): id is string => !!id && /^[0-9a-f-]{36}$/i.test(id),
    );
    if (!ids.length) return;
    const c = new AbortController();
    api<{ id: string; displayName: string }[]>(
      "identity/actor-names?" +
        new URLSearchParams(ids.map((id) => ["id", id])),
      "GET",
      undefined,
      c.signal,
    )
      .then((items) =>
        setNames(Object.fromEntries(items.map((x) => [x.id, x.displayName]))),
      )
      .catch(() => {});
    return () => c.abort();
  }, [record.createdBy, record.updatedBy, actorNames]);
  return (
    <Details
      values={[
        ...fields,
        [
          "Created by",
          record.createdBy
            ? names[record.createdBy] || record.createdBy
            : "System",
        ],
        ["Created at", timestamp(record.createdAt)],
        [
          "Updated by",
          record.updatedBy
            ? names[record.updatedBy] || record.updatedBy
            : "System",
        ],
        ["Updated at", timestamp(record.updatedAt)],
        ["Record ID", record.id],
      ]}
    />
  );
}
export function SecretDialog({
  title,
  token,
  expires,
  close,
}: {
  title: string;
  token: string;
  expires: string;
  close: () => void;
}) {
  const [copied, setCopied] = useState(false);
  return (
    <Modal title={title} close={close}>
      <p className="mb-3">
        Copy this one-time credential to the authorized private channel or
        secret store. It cannot be retrieved again.
      </p>
      <textarea
        readOnly
        aria-label="Credential"
        className="!h-24 font-mono text-sm"
        value={token}
      />
      <p className="mt-2 text-muted">Expires {timestamp(expires)}</p>
      <div className="flex justify-end gap-2 mt-4">
        <button
          className="btn"
          onClick={async () => {
            try {
              await navigator.clipboard.writeText(token);
              setCopied(true);
            } catch {
              setCopied(false);
            }
          }}
        >
          {copied ? "Copied" : "Copy credential"}
        </button>
        <button className="btn btn-primary" onClick={close}>
          Done
        </button>
      </div>
    </Modal>
  );
}
