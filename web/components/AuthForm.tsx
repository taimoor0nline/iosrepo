"use client";
import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { api } from "../lib/api";
import { Field, ErrorState } from "./Ui";
export default function AuthForm({
  reset = false,
  forgot = false,
  sso = false,
  ssoFailed = false,
}: {
  reset?: boolean;
  forgot?: boolean;
  sso?: boolean;
  ssoFailed?: boolean;
}) {
  const [username, setUsername] = useState(""),
    [password, setPassword] = useState(""),
    [token, setToken] = useState(""),
    [error, setError] = useState(
      ssoFailed
        ? "Federated sign-in was not accepted. Try again or use your local account."
        : "",
    ),
    [requested, setRequested] = useState(false),
    [busy, setBusy] = useState(false);
  const router = useRouter();
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy || requested) return;
    setBusy(true);
    setError("");
    try {
      if (forgot) {
        await api("identity/password/recovery-request", "POST", { username });
        setRequested(true);
        return;
      }
      await api(
        reset ? "identity/password/reset" : "identity/login",
        "POST",
        reset ? { token, newPassword: password } : { username, password },
      );
      router.replace(reset ? "/login" : "/profile");
      router.refresh();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <main className="min-h-dvh grid place-items-center p-5">
      <div className="w-full max-w-sm">
        <div className="mb-8">
          <span className="inline-grid place-items-center rounded-lg bg-accent text-white font-bold w-10 h-10 mb-3">
            AF
          </span>
          <h1 className="text-3xl font-bold">AxonForge</h1>
          <p className="text-muted">Industrial robotics and edge automation</p>
        </div>
        <form onSubmit={submit} className="panel grid gap-4 p-6">
          <h2 className="text-xl font-semibold">
            {forgot ? "Forgot password" : reset ? "Reset password" : "Sign in"}
          </h2>
          {error && <ErrorState error={error} />}
          {reset ? (
            <Field label="Recovery token">
              <input
                required
                value={token}
                onChange={(e) => setToken(e.target.value)}
                autoComplete="off"
              />
            </Field>
          ) : (
            <Field label="Username">
              <input
                required
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                autoComplete="username"
              />
            </Field>
          )}
          {!forgot && (
            <Field label={reset ? "New password" : "Password"}>
              <input
                required
                type="password"
                minLength={reset ? 15 : undefined}
                maxLength={128}
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                autoComplete={reset ? "new-password" : "current-password"}
              />
            </Field>
          )}
          {requested && (
            <p role="status">
              If email recovery is available for your account, a recovery code
              will be sent to your verified address.
            </p>
          )}
          <button className="btn btn-primary" disabled={busy || requested}>
            {busy
              ? "Please wait…"
              : forgot
                ? "Request recovery code"
                : reset
                  ? "Reset password"
                  : "Sign in"}
          </button>
          {sso && !forgot && !reset && (
            <button
              type="button"
              className="btn"
              onClick={() => {
                // The OAuth authorization endpoint requires a full document navigation.
                // eslint-disable-next-line @next/next/no-location-assign-relative-destination
                window.location.assign("/api/sso/start");
              }}
            >
              Sign in with organization SSO
            </button>
          )}
          <Link
            className="text-accent underline"
            href={reset || forgot ? "/login" : "/forgot"}
          >
            {reset || forgot ? "Return to sign in" : "Forgot password"}
          </Link>
          {!reset && (
            <Link className="text-accent underline" href="/reset">
              Use a recovery token
            </Link>
          )}
          {reset && (
            <p className="text-xs text-muted">
              Use the token sent to your verified email or issued by your
              administrator.
            </p>
          )}
        </form>
      </div>
    </main>
  );
}
