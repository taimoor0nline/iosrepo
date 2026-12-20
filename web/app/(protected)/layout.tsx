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
  let response: Response;
  try {
    response = await fetch(
      (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080").replace(
        /\/$/,
        "",
      ) + "/api/v1/identity/me",
      {
        headers: { Authorization: "Bearer " + token },
        cache: "no-store",
        signal: AbortSignal.timeout(10000),
      },
    );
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
  return <Shell me={me}>{children}</Shell>;
}
