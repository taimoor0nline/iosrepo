export type Query = {
  page: number;
  pageSize: number;
  sortBy: string;
  sortDirection: "asc" | "desc";
  search: string;
  status: string;
  createdFrom: string;
  createdTo: string;
  updatedFrom: string;
  updatedTo: string;
  createdBy: string;
  updatedBy: string;
};
export function defaults(sortBy: string): Query {
  return {
    page: 1,
    pageSize: 25,
    sortBy,
    sortDirection: "asc",
    search: "",
    status: "",
    createdFrom: "",
    createdTo: "",
    updatedFrom: "",
    updatedTo: "",
    createdBy: "",
    updatedBy: "",
  };
}
// Input dates are local calendar dates in the browser's configured IANA zone. Construct the next calendar day, not +24h.
export function dayBoundary(date: string, next = false): string {
  const [y, m, d] = date.split("-").map(Number);
  return new Date(y, m - 1, d + (next ? 1 : 0)).toISOString();
}
export function queryString(
  q: Query,
  mode: "audit" | "sessions" | "observations" | "external" = "audit",
) {
  const p = new URLSearchParams({
    page: String(q.page),
    pageSize: String(q.pageSize),
    sortBy: q.sortBy,
    sortDirection: q.sortDirection,
  });
  if (mode === "external") {
    if (q.search) p.set("search", q.search);
    return p.toString();
  }
  if (mode === "sessions") return p.toString();
  if (mode === "observations") {
    if (q.search) p.set("search", q.search);
    if (q.status) p.set("status", q.status);
    if (q.createdFrom && q.createdTo && q.createdFrom > q.createdTo)
      throw new Error("Start date must not be after end date.");
    if (q.createdFrom) p.set("observedFrom", dayBoundary(q.createdFrom));
    if (q.createdTo)
      p.set("observedToExclusive", dayBoundary(q.createdTo, true));
    return p.toString();
  }
  for (const key of ["search", "status", "createdBy", "updatedBy"] as const)
    if (q[key]) p.set(key, q[key]);
  for (const prefix of ["created", "updated"] as const) {
    const from = q[prefix === "created" ? "createdFrom" : "updatedFrom"],
      to = q[prefix === "created" ? "createdTo" : "updatedTo"];
    if (from && to && from > to)
      throw new Error("Start date must not be after end date.");
    if (from) p.set(prefix + "From", dayBoundary(from));
    if (to) p.set(prefix + "ToExclusive", dayBoundary(to, true));
  }
  return p.toString();
}
