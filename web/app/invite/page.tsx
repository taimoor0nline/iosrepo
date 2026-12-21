"use client";
import { useEffect, useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { api, ApiError } from "../../lib/api";
import { AuthFrame } from "../../components/AuthForm";
import { NewPasswordFields } from "../../components/NewAccountFields";
import { ErrorState } from "../../components/Ui";

export default function AcceptInvite() {
  const token = useRef("");
  const [status, setStatus] = useState<
      "loading" | "missing" | "ready" | "accepted"
    >("loading"),
    [password, setPassword] = useState(""),
    [confirmation, setConfirmation] = useState(""),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  useEffect(() => {
    // Fragments stay out of HTTP requests. Remove them from the history entry
    // before rendering the form and retain the secret only in this page.
    function readInvitation() {
      if (window.location.hash) {
        const fragment = window.location.hash.slice(1);
        window.history.replaceState(window.history.state, "", "/invite");
        token.current = /^[a-f0-9]{64}$/.test(fragment) ? fragment : "";
      }
      setPassword("");
      setConfirmation("");
      setError("");
      setStatus(token.current ? "ready" : "missing");
    }
    queueMicrotask(readInvitation);
    window.addEventListener("hashchange", readInvitation);
    return () => window.removeEventListener("hashchange", readInvitation);
  }, []);
  async function submit(event: FormEvent) {
    event.preventDefault();
    if (busy || !token.current) return;
    if (confirmation !== password) {
      setError("Passwords must match.");
      return;
    }
    setError("");
    setBusy(true);
    const current = token.current;
    try {
      await api("identity/invitations/accept", "POST", {
        token: current,
        password,
      });
      if (token.current !== current) return;
      token.current = "";
      setPassword("");
      setConfirmation("");
      setStatus("accepted");
    } catch (e) {
      if (token.current !== current) return;
      setError(
        e instanceof ApiError && e.status === 400
          ? "This invitation cannot be accepted. Ask your administrator for a new link."
          : (e as Error).message,
      );
    } finally {
      setBusy(false);
    }
  }
  return (
    <AuthFrame>
      <div className="panel grid gap-4 p-6">
        <h2 className="text-xl font-semibold">Accept invitation</h2>
        {status === "loading" && <p role="status">Loading invitation…</p>}
        {status === "missing" && (
          <ErrorState error="Open the complete invitation link from your administrator." />
        )}
        {status === "ready" && (
          <form className="grid gap-4" onSubmit={submit}>
            {error && <ErrorState error={error} />}
            <fieldset disabled={busy} className="grid gap-4">
              <NewPasswordFields
                {...{ password, confirmation, setPassword, setConfirmation }}
              />
              <button className="btn btn-primary">
                {busy ? "Accepting…" : "Accept invitation"}
              </button>
            </fieldset>
          </form>
        )}
        {status === "accepted" && (
          <p role="status">
            Invitation accepted. Sign in with the username provided by your
            administrator.
          </p>
        )}
        <Link className="text-accent underline" href="/login">
          Sign in
        </Link>
      </div>
    </AuthFrame>
  );
}
