import AuthForm from "../../components/AuthForm";
import { ssoConfig } from "../../lib/federated";
export default async function Login({
  searchParams,
}: {
  searchParams: Promise<{ sso?: string }>;
}) {
  return (
    <AuthForm
      sso={!!ssoConfig()}
      ssoFailed={(await searchParams).sso === "failed"}
    />
  );
}
