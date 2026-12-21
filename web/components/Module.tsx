"use client";
import { useIdentity } from "./Shell";
import OrganizationAdmin from "./OrganizationAdmin";
import Invitations from "./Invitations";
import Profile from "./Profile";
import {
  WorkspaceContext,
  WorkspaceCatalog,
  catalog,
  type CatalogResource,
} from "./Workspace";
import Directory from "./Directory";
import Gateways from "./Gateways";
import Channels from "./Channels";
import Observations from "./Observations";
import Simvora from "./Simvora";
import ControllerTraining from "./ControllerTraining";
import ExternalReferences from "./ExternalReferences";
import Fleet from "./Fleet";
import Retention from "./Retention";
import Advisories from "./Advisories";
import Engineering, { engineeringModules } from "./Engineering";
import EquipmentProfiles from "./EquipmentProfiles";
import { Assets, Sessions, Email } from "./ReadModules";
export default function Module({
  module,
  userId,
}: {
  module: string;
  userId?: string;
}) {
  const me = useIdentity();
  if (me.isService)
    return (
      <p role="alert">
        Service credentials cannot access the administration interface.
      </p>
    );
  if (module === "organizations" && me.platform)
    return <OrganizationAdmin commercial={me.platform.commercial} />;
  if (
    module === "invitations" &&
    !me.isPartner &&
    me.permissions.includes("invitations.manage")
  )
    return <Invitations />;
  if (module === "profile") return <Profile />;
  if (
    module === "sessions" &&
    (!userId ||
      userId === me.actorId ||
      me.permissions.includes("identity.manage"))
  )
    return <Sessions userId={userId} />;
  if (
    module === "observations" &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <Observations />;
  if (
    module === "controller-training" &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <ControllerTraining />;
  if (
    module === "simvora" &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <Simvora />;
  if (
    module === "equipment-profiles" &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <EquipmentProfiles />;
  if (
    Object.hasOwn(engineeringModules, module) &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return (
      <Engineering
        key={module}
        module={module as keyof typeof engineeringModules}
      />
    );
  if (
    (module === "advisory-rules" || module === "advisory-events") &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <Advisories key={module} events={module === "advisory-events"} />;
  if (
    module === "fleet" &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <Fleet />;
  if (
    module === "external-references" &&
    me.permissions.includes("registry.read") &&
    !me.isPartner
  )
    return <ExternalReferences />;
  if (module === "assets" && me.permissions.includes("registry.read"))
    return <Assets />;
  if (me.permissions.includes("identity.manage")) {
    if (module === "users" || module === "roles" || module === "services")
      return <Directory key={module} module={module} />;
    if (
      module === "telemetry-retention" &&
      !me.isPartner &&
      me.permissions.includes("registry.read")
    )
      return <Retention />;
    if (module === "email") return <Email />;
    if (module === "gateways") return <Gateways />;
    if (module === "channels" && !me.isPartner) return <Channels />;
    if (module === "workspace") return <WorkspaceContext />;
    if (Object.hasOwn(catalog, module))
      return (
        <WorkspaceCatalog key={module} resource={module as CatalogResource} />
      );
  }
  return <p role="alert">Access denied.</p>;
}
