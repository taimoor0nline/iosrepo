import Link from "next/link";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import Shell from "../../components/Shell";
import type { Me } from "../../lib/api";
export default async function ProtectedLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  const token = (await cookies()).get("axonforge_session")?.value;
  if (!token) redirect("/login");
  const base =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080").replace(
      /\/$/,
      "",
    ) + "/api/v1/";
  const request = (path: string) =>
    fetch(base + path, {
      headers: { Authorization: "Bearer " + token },
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(10000),
    });
  let response: Response;
  try {
    response = await request("identity/me");
  } catch {
    return (
      <main className="p-5" role="alert">
        Application API unavailable.{" "}
        <Link className="underline" href="/profile">
          Retry
        </Link>
      </main>
    );
  }
  if (response.status === 401) redirect("/login");
  if (!response.ok)
    return (
      <main className="p-5" role="alert">
        Unable to verify your session.{" "}
        <Link href="/login" className="underline">
          Sign in again
        </Link>
      </main>
    );
  const me: Me = await response.json();
  let platform;
  if (
    !me.isService &&
    !me.isPartner &&
    me.permissions.includes("identity.manage")
  ) {
    try {
      const access = await request("platform/access");
      const flags = access.ok ? await access.json() : null;
      if (flags?.canManage === true)
        platform = { commercial: flags.commercial === true };
    } catch {
      // Only expose host controls on a positive decision from the API.
    }
  }
  return <Shell me={{ ...me, platform }}>{children}</Shell>;
}
