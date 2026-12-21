export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
  ) {
    super(message);
  }
}
export async function api<T>(
  path: string,
  method = "GET",
  body?: unknown,
  signal?: AbortSignal,
): Promise<T> {
  const res = await fetch("/api/backend/" + path, {
    method,
    signal,
    cache: "no-store",
    headers:
      body === undefined ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!res.ok) {
    const data = await res.json().catch(() => null);
    if (
      res.status === 401 &&
      ![
        "identity/login",
        "identity/password/reset",
        "identity/password/recovery-request",
        "identity/invitations/accept",
      ].includes(path)
    )
      // eslint-disable-next-line @next/next/no-location-assign-relative-destination -- full reload discards authenticated client state
      window.location.assign("/login");
    throw new ApiError(
      res.status,
      data?.title ||
        (res.status === 403
          ? "Access denied"
          : res.status === 409
            ? "Record changed or conflicts with existing data. Refresh and retry."
            : "Request failed (" + res.status + ")"),
    );
  }
  return res.status === 204 ? (undefined as T) : ((await res.json()) as T);
}
export interface Page<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  unfilteredCount: number | null;
}
export interface Me {
  actorId: string;
  displayName: string;
  permissions: string[];
  isService: boolean;
  isPartner: boolean;
  organizationId: string;
  workspaceId: string;
}
export interface Audited {
  id: string;
  version: string;
  createdBy: string | null;
  createdAt: string;
  updatedBy: string | null;
  updatedAt: string;
}
export interface Account extends Audited {
  username: string;
  displayName: string;
  roleId: string;
  roleName: string;
  additionalRoleIds: string[];
  additionalRoleNames: string[];
  enabled: boolean;
}
export interface Role extends Audited {
  name: string;
  permissions: string[];
}
export interface Asset extends Audited {
  code: string;
  name: string;
  siteId: string;
  locationId: string | null;
  status: string;
}
export interface Delivery extends Audited {
  template: string;
  recipient: string;
  status: string;
  attempts: number;
}
export interface Session {
  id: string;
  issuedAt: string;
  expiresAt: string;
  isCurrent: boolean;
}
export interface Actor {
  id: string;
  displayName: string;
}
