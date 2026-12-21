import { notFound } from "next/navigation";
import Module from "../../../components/Module";
export default async function Page({
  params,
  searchParams,
}: {
  params: Promise<{ module: string }>;
  searchParams: Promise<{ userId?: string | string[] }>;
}) {
  const { module } = await params;
  const { userId } = await searchParams;
  if (
    ![
      "profile",
      "sessions",
      "assets",
      "fleet",
      "equipment-profiles",
      "retrofit-projects",
      "component-inventory",
      "retrofit-bom",
      "commissioning-checklists",
      "robot-models",
      "firmware-artifacts",
      "validation-test-cases",
      "validation-evidence",
      "retrofit-handover",

      "organizations",
      "invitations",
      "users",
      "roles",
      "services",
      "email",
      "gateways",
      "channels",
      "observations",
      "telemetry-retention",
      "advisory-rules",
      "advisory-events",
      "simvora",
      "external-references",
      "controller-training",
      "workspace",
      "teams",
      "team-members",
      "customers",
      "sites",
      "locations",
      "partners",
      "partner-accounts",
      "partner-sites",
      "core-bindings",
    ].includes(module)
  )
    notFound();
  return (
    <Module
      module={module}
      userId={typeof userId === "string" ? userId : undefined}
    />
  );
}
