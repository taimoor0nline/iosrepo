import Link from "next/link";
import AuthForm, { AuthFrame } from "../../components/AuthForm";
import { ssoConfig } from "../../lib/federated";
export default async function Login({
  searchParams,
}: {
  searchParams: Promise<{ sso?: string }>;
}) {
  const enabled = !!ssoConfig();
  const { sso } = await searchParams;
  // A cross-site redirect chain can omit Strict cookies. Navigate from a
  // same-site page and let the protected layout verify the actual session.
  if (enabled && sso === "continue") {
    return (
      <AuthFrame>
        <div className="panel grid gap-4 p-6">
          <h2 className="text-xl font-semibold">Organization sign-in</h2>
          <Link href="/profile" prefetch={false} className="btn btn-primary">
            Continue to AxonForge
          </Link>
          <Link className="text-accent underline" href="/login">
            Return to sign in
          </Link>
        </div>
      </AuthFrame>
    );
  }
  return <AuthForm sso={enabled} ssoFailed={sso === "failed"} />;
}
