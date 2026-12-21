import type { Me } from "./api";

export function canImportStudio(
  actor: Pick<Me, "isService" | "isPartner" | "permissions">,
  enabled?: boolean,
) {
  return (
    enabled === true &&
    !actor.isService &&
    !actor.isPartner &&
    ["registry.read", "identity.manage", "kinematics.use"].every((permission) =>
      actor.permissions.includes(permission),
    )
  );
}

export type StudioProject = {
  id: string;
  version: string;
  profileRevision: string;
  lifecycle: string;
};

function identifier(value: string) {
  return (
    /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i.test(
      value,
    ) && value !== "00000000-0000-0000-0000-000000000000"
  );
}

export function resultRequest(
  run: string,
  selected: string,
  project: StudioProject | null,
) {
  const runId = run.trim();
  if (!identifier(runId)) throw Error("Enter the Studio run ID as a UUID.");
  if (
    !project ||
    selected !== project.id ||
    ![project.id, project.version, project.profileRevision].every(identifier) ||
    !["draft", "reviewed"].includes(project.lifecycle)
  )
    throw Error("Select a current project with an approved equipment profile.");
  return {
    runId,
    projectId: project.id,
    projectVersion: project.version,
    profileRevision: project.profileRevision,
  };
}

export function usageQuery(from: string, to: string, today: string) {
  function utcDay(date: string) {
    const value = Date.parse(date + "T00:00:00Z");
    if (
      !Number.isFinite(value) ||
      new Date(value).toISOString().slice(0, 10) !== date
    )
      throw Error("Select valid UTC dates.");
    return value;
  }
  if (from > to || to > today || utcDay(to) - utcDay(from) > 30 * 86400000)
    throw Error("Select up to 31 days ending on or before today (UTC).");
  return new URLSearchParams({ from, to }).toString();
}
