"use client";
import { useState, useEffect, type FormEvent } from "react";
import { api } from "../lib/api";
import { useIdentity } from "./Shell";
import { PageHeader, Field, ErrorState } from "./Ui";
export default function Profile() {
  const me = useIdentity();
  const [username, setUsername] = useState(""),
    [displayName, setDisplayName] = useState(me.displayName),
    [version, setVersion] = useState(""),
    [old, setOld] = useState(""),
    [password, setPassword] = useState(""),
    [error, setError] = useState(""),
    [notice, setNotice] = useState(""),
    [busy, setBusy] = useState(false);
  useEffect(() => {
    const c = new AbortController();
    api<{ username: string; displayName: string; version: string }>(
      "identity/profile",
      "GET",
      undefined,
      c.signal,
    )
      .then((x) => {
        setUsername(x.username);
        setDisplayName(x.displayName);
        setVersion(x.version);
      })
      .catch((e) => {
        if (!c.signal.aborted) setError(e.message);
      });
    return () => c.abort();
  }, []);
  async function submit(e: FormEvent, changePassword: boolean) {
    e.preventDefault();
    if (busy) return;
    setError("");
    setNotice("");
    setBusy(true);
    try {
      if (changePassword) {
        await api("identity/password/change", "POST", {
          currentPassword: old,
          newPassword: password,
        });
        // eslint-disable-next-line @next/next/no-location-assign-relative-destination -- full reload discards authenticated client state
        window.location.assign("/login");
      } else {
        const x = await api<{ version: string }>("identity/me", "PUT", {
          displayName,
          version,
        });
        setVersion(x.version);
        setNotice("Profile saved.");
      }
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <PageHeader title="Profile" />
      {error && <ErrorState error={error} />}{" "}
      {notice && (
        <p role="status" className="text-emerald-800 mb-3">
          {notice}
        </p>
      )}
      <div className="grid gap-4 lg:grid-cols-2">
        <form
          className="panel p-5 grid gap-4"
          onSubmit={(e) => submit(e, false)}
        >
          <h2 className="text-lg font-semibold">Account details</h2>
          <Field label="Username">
            <input readOnly value={username} />
          </Field>
          <Field label="Display name">
            <input
              required
              value={displayName}
              maxLength={200}
              onChange={(e) => setDisplayName(e.target.value)}
            />
          </Field>
          <div>
            <p className="font-medium mb-1">Permissions</p>
            <p className="text-muted break-words">
              {me.permissions.join(", ") || "None"}
            </p>
          </div>
          <button
            className="btn btn-primary justify-self-end"
            disabled={busy || !version}
          >
            Save profile
          </button>
        </form>
        <form
          onSubmit={(e) => submit(e, true)}
          className="panel p-5 grid gap-4"
        >
          <h2 className="text-lg font-semibold">Change password</h2>
          <Field label="Current password">
            <input
              required
              type="password"
              autoComplete="current-password"
              value={old}
              onChange={(e) => setOld(e.target.value)}
            />
          </Field>
          <Field label="New password (15–128 characters)">
            <input
              required
              type="password"
              autoComplete="new-password"
              minLength={15}
              maxLength={128}
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </Field>
          <p className="text-sm text-muted">
            Changing your password signs out all active sessions.
          </p>
          <button className="btn btn-primary justify-self-end" disabled={busy}>
            Change password
          </button>
        </form>
      </div>
    </>
  );
}
