"use client";
import { useIdentity } from "./Shell";
import Profile from "./Profile";
import {
  WorkspaceContext,
  WorkspaceCatalog,
  catalog,
  type CatalogResource,
} from "./Workspace";
import Directory from "./Directory";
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
  if (module === "profile") return <Profile />;
  if (
    module === "sessions" &&
    (!userId ||
      userId === me.actorId ||
      me.permissions.includes("identity.manage"))
  )
    return <Sessions userId={userId} />;
  if (module === "assets" && me.permissions.includes("registry.read"))
    return <Assets />;
  if (me.permissions.includes("identity.manage")) {
    if (module === "users" || module === "roles" || module === "services")
      return <Directory key={module} module={module} />;
    if (module === "email") return <Email />;
    if (module === "workspace") return <WorkspaceContext />;
    if (Object.hasOwn(catalog, module))
      return (
        <WorkspaceCatalog key={module} resource={module as CatalogResource} />
      );
  }
  return <p role="alert">Access denied.</p>;
}
