"use client";
import { useState, useEffect, useMemo, type ReactNode } from "react";
import {
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  ChevronsLeft,
  ChevronsRight,
  ChevronLeft,
  ChevronRight,
  Filter,
  RefreshCw,
} from "lucide-react";
import { api, type Page, type Actor, type Audited } from "../lib/api";
import { defaults, queryString, type Query } from "../lib/query";
import { ErrorState, Field } from "./Ui";
import { useTableStateCache } from "./TableState";
export type Column<T> = {
  key: string;
  label: string;
  sort?: boolean;
  cell: (row: T, names: Record<string, string>) => ReactNode;
};
export const timestamp = (value: string) =>
  new Date(value).toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
export const auditColumns = <T extends Audited>(): Column<T>[] => [
  {
    key: "createdBy",
    label: "Created by",
    sort: true,
    cell: (x, n) => (x.createdBy ? n[x.createdBy] || x.createdBy : "System"),
  },
  {
    key: "createdAt",
    label: "Created at",
    sort: true,
    cell: (x) => timestamp(x.createdAt),
  },
  {
    key: "updatedBy",
    label: "Updated by",
    sort: true,
    cell: (x, n) => (x.updatedBy ? n[x.updatedBy] || x.updatedBy : "System"),
  },
  {
    key: "updatedAt",
    label: "Updated at",
    sort: true,
    cell: (x) => timestamp(x.updatedAt),
  },
];
function ActorFilter({
  label,
  value,
  change,
}: {
  label: string;
  value: string;
  change: (id: string) => void;
}) {
  const [search, setSearch] = useState(""),
    [items, setItems] = useState<Actor[]>([]),
    [selected, setSelected] = useState<Actor | null>(null),
    [error, setError] = useState("");
  useEffect(() => {
    const abort = new AbortController();
    const t = setTimeout(() => {
      api<Page<Actor>>(
        "identity/actors?pageSize=25&search=" + encodeURIComponent(search),
        "GET",
        undefined,
        abort.signal,
      )
        .then((p) => {
          setItems(p.items);
          setError("");
        })
        .catch((e) => {
          if (!abort.signal.aborted) setError(e.message);
        });
    }, 200);
    return () => {
      clearTimeout(t);
      abort.abort();
    };
  }, [search]);
  useEffect(() => {
    if (!value) return;
    const abort = new AbortController();
    api<Actor[]>(
      "identity/actor-names?id=" + encodeURIComponent(value),
      "GET",
      undefined,
      abort.signal,
    )
      .then((x) => setSelected(x[0] || null))
      .catch(() => {});
    return () => abort.abort();
  }, [value]);
  const filtered =
    selected?.id === value && !items.some((x) => x.id === value)
      ? [selected, ...items]
      : items;
  return (
    <div className="grid gap-1">
      <Field label={"Search " + label.toLowerCase()}>
        <input
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          maxLength={100}
          placeholder="Find person…"
        />
      </Field>
      <Field label={label}>
        <select
          aria-label={label}
          value={value}
          onChange={(e) => change(e.target.value)}
        >
          <option value="">All actors</option>
          {value && !filtered.some((x) => x.id === value) && (
            <option value={value}>{value}</option>
          )}
          {filtered.map((x) => (
            <option key={x.id} value={x.id}>
              {x.displayName} ({x.id.slice(0, 8)})
            </option>
          ))}
        </select>
      </Field>
      {error && (
        <span role="alert" className="text-red-700 text-xs">
          {error}
        </span>
      )}
    </div>
  );
}
type DataTableProps<T extends { id: string }> = {
  endpoint: string;
  columns: Column<T>[];
  sort: string;
  actions?: (row: T) => ReactNode;
  statuses?: string[];
  revision?: number;
  mode?: "audit" | "sessions" | "observations" | "external";
  extra?: string;
  actorNames?: boolean;
};
export function DataTable<T extends { id: string }>(props: DataTableProps<T>) {
  return (
    <DataTableContent
      key={[props.endpoint, props.extra ?? "", props.mode ?? "audit"].join("|")}
      {...props}
    />
  );
}
function DataTableContent<T extends { id: string }>({
  endpoint,
  columns,
  sort,
  actions,
  statuses,
  revision = 0,
  mode = "audit",
  extra = "",
  actorNames = true,
}: DataTableProps<T>) {
  const cache = useTableStateCache();
  const key = [endpoint, extra, mode].join("|");
  const [q, setQ] = useState(
      () =>
        cache?.get(key)?.query ?? {
          ...defaults(sort),
          ...(mode === "observations"
            ? { sortDirection: "desc" as const }
            : {}),
        },
    ),
    [draft, setDraft] = useState(
      () => cache?.get(key)?.draft ?? defaults(sort),
    ),
    [advanced, setAdvanced] = useState(
      () => cache?.get(key)?.advanced ?? false,
    ),
    [hidden, setHidden] = useState<string[]>(
      () => cache?.get(key)?.hidden ?? [],
    ),
    [data, setData] = useState<Page<T> | null>(null),
    [error, setError] = useState(""),
    [loading, setLoading] = useState(true),
    [refresh, setRefresh] = useState(0),
    [names, setNames] = useState<Record<string, string>>({});
  useEffect(() => {
    if (cache) {
      cache.set(key, { query: q, draft, advanced, hidden });
      // Bound the cache for dynamic scoped list routes.
      if (cache.size > 64) {
        const oldest = cache.keys().next().value;
        if (oldest !== undefined) cache.delete(oldest);
      }
    }
  }, [cache, key, q, draft, advanced, hidden]);
  const query = useMemo(() => queryString(q, mode), [q, mode]);
  useEffect(() => {
    const controller = new AbortController();
    let active = true;
    // Defer state updates so effect remains safe under React's strict-mode replay.
    queueMicrotask(() => {
      if (active) {
        setLoading(true);
        setError("");
      }
    });
    api<Page<T>>(
      endpoint + "?" + query + extra,
      "GET",
      undefined,
      controller.signal,
    )
      .then(async (result) => {
        if (!active) return;
        const ids = [
          ...new Set(
            result.items.flatMap((x) => {
              const a = x as unknown as Partial<Audited>;
              return [a.createdBy, a.updatedBy].filter(
                (id): id is string => !!id,
              );
            }),
          ),
        ];
        if (actorNames && mode === "audit" && ids.length) {
          try {
            const values = await api<Actor[]>(
              "identity/actor-names?" +
                new URLSearchParams(ids.map((id) => ["id", id])),
              "GET",
              undefined,
              controller.signal,
            );
            if (active)
              setNames(
                Object.fromEntries(values.map((x) => [x.id, x.displayName])),
              );
          } catch {
            if (active) setNames({});
          }
        }
        if (!active) return;
        if (
          result.items.length === 0 &&
          result.totalCount > 0 &&
          result.page > Math.ceil(result.totalCount / result.pageSize)
        ) {
          setQ((x) => ({
            ...x,
            page: Math.ceil(result.totalCount / result.pageSize),
          }));
          return;
        }
        setData(result);
        setLoading(false);
      })
      .catch((e) => {
        if (active && !controller.signal.aborted) {
          setError(e.message);
          setData(null);
          setLoading(false);
        }
      });
    return () => {
      active = false;
      controller.abort();
    };
  }, [endpoint, query, extra, revision, refresh, actorNames, mode]);
  const setFilter = (key: keyof Query, value: string) =>
    setDraft((x) => ({ ...x, [key]: value }));
  function apply() {
    try {
      queryString(draft, mode);
      setError("");
      setQ((x) => ({
        ...draft,
        page: 1,
        pageSize: x.pageSize,
        sortBy: x.sortBy,
        sortDirection: x.sortDirection,
      }));
    } catch (e) {
      setError((e as Error).message);
    }
  }
  function clear() {
    const clean = {
      ...defaults(sort),
      ...(mode === "observations" ? { sortDirection: "desc" as const } : {}),
    };
    setDraft(clean);
    setQ(clean);
    setError("");
  }
  function changePage(page: number) {
    setQ((x) => ({ ...x, page }));
  }
  const pages = Math.max(1, Math.ceil((data?.totalCount || 0) / q.pageSize)),
    visible = columns.filter((c) => !hidden.includes(c.key));
  const activeFilters = [
    "search",
    "status",
    "createdFrom",
    "createdTo",
    "updatedFrom",
    "updatedTo",
    "createdBy",
    "updatedBy",
  ].filter((k) => q[k as keyof Query]).length;
  return (
    <section className="panel" aria-label="Records">
      <div className="p-3 border-b border-line">
        <form
          className="flex flex-wrap items-end gap-2"
          onSubmit={(e) => {
            e.preventDefault();
            apply();
          }}
        >
          {mode !== "sessions" && (
            <>
              <div className="flex-1 min-w-[160px]">
                <Field label="Search">
                  <input
                    placeholder="Search records…"
                    value={draft.search}
                    maxLength={100}
                    onChange={(e) => setFilter("search", e.target.value)}
                  />
                </Field>
              </div>
              {statuses && (
                <div className="w-36">
                  <Field label={mode === "observations" ? "Quality" : "Status"}>
                    <select
                      value={draft.status}
                      onChange={(e) => setFilter("status", e.target.value)}
                    >
                      <option value="">
                        {mode === "observations"
                          ? "All qualities"
                          : "All statuses"}
                      </option>
                      {statuses.map((s) => (
                        <option key={s} value={s}>
                          {s}
                        </option>
                      ))}
                    </select>
                  </Field>
                </div>
              )}
              {mode !== "external" && (
                <button
                  type="button"
                  className="btn"
                  aria-expanded={advanced}
                  onClick={() => setAdvanced(!advanced)}
                >
                  <Filter size={15} /> Filters
                  {activeFilters > 0 ? " (" + activeFilters + ")" : ""}
                </button>
              )}
              <button className="btn btn-primary" type="submit">
                Apply
              </button>
              <button className="btn" type="button" onClick={clear}>
                Clear
              </button>
            </>
          )}
          <button
            className="btn"
            type="button"
            onClick={() => setRefresh((x) => x + 1)}
            aria-label="Refresh table"
            title="Refresh table"
          >
            <RefreshCw size={16} />
          </button>
          <details className="relative">
            <summary className="btn list-none">Columns</summary>
            <div className="absolute right-0 z-10 panel p-3 grid gap-2 min-w-40">
              {columns.map((c, i) => (
                <label key={c.key} className="flex gap-2 items-center">
                  <input
                    type="checkbox"
                    aria-label={"Show " + c.label + " column"}
                    disabled={i === 0}
                    checked={!hidden.includes(c.key)}
                    onChange={(e) =>
                      setHidden((x) =>
                        e.target.checked
                          ? x.filter((k) => k !== c.key)
                          : [...x, c.key],
                      )
                    }
                  />
                  {c.label}
                </label>
              ))}
            </div>
          </details>
        </form>
        {mode !== "sessions" && mode !== "external" && advanced && (
          <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-3 mt-3 pt-3 border-t border-line">
            <div className="grid grid-cols-2 gap-2">
              <Field
                label={
                  mode === "observations" ? "Observed from" : "Created from"
                }
              >
                <input
                  type="date"
                  value={draft.createdFrom}
                  onChange={(e) => setFilter("createdFrom", e.target.value)}
                />
              </Field>
              <Field
                label={mode === "observations" ? "Observed to" : "Created to"}
              >
                <input
                  type="date"
                  value={draft.createdTo}
                  onChange={(e) => setFilter("createdTo", e.target.value)}
                />
              </Field>
            </div>
            {mode === "audit" && (
              <div className="grid grid-cols-2 gap-2">
                <Field label="Updated from">
                  <input
                    type="date"
                    value={draft.updatedFrom}
                    onChange={(e) => setFilter("updatedFrom", e.target.value)}
                  />
                </Field>
                <Field label="Updated to">
                  <input
                    type="date"
                    value={draft.updatedTo}
                    onChange={(e) => setFilter("updatedTo", e.target.value)}
                  />
                </Field>
              </div>
            )}
            {actorNames && mode === "audit" && (
              <>
                <ActorFilter
                  label="Created by"
                  value={draft.createdBy}
                  change={(id) => setFilter("createdBy", id)}
                />
                <ActorFilter
                  label="Updated by"
                  value={draft.updatedBy}
                  change={(id) => setFilter("updatedBy", id)}
                />
              </>
            )}
            <p className="text-xs text-muted self-end">
              Dates use {Intl.DateTimeFormat().resolvedOptions().timeZone}.
            </p>
          </div>
        )}
      </div>
      {error && (
        <div className="p-3">
          <ErrorState error={error} retry={() => setRefresh((x) => x + 1)} />
        </div>
      )}
      <div className="overflow-x-auto" aria-busy={loading}>
        <table className="w-full border-collapse">
          <thead>
            <tr>
              {visible.map((c) => (
                <th
                  key={c.key}
                  aria-sort={
                    c.sort
                      ? q.sortBy === c.key
                        ? q.sortDirection === "asc"
                          ? "ascending"
                          : "descending"
                        : "none"
                      : undefined
                  }
                  scope="col"
                >
                  {c.sort ? (
                    <button
                      type="button"
                      className="inline-flex gap-1 items-center"
                      onClick={() =>
                        setQ((x) => ({
                          ...x,
                          page: 1,
                          sortBy: c.key,
                          sortDirection:
                            x.sortBy === c.key && x.sortDirection === "asc"
                              ? "desc"
                              : "asc",
                        }))
                      }
                    >
                      {c.label}
                      {q.sortBy === c.key ? (
                        q.sortDirection === "asc" ? (
                          <ArrowUp size={13} />
                        ) : (
                          <ArrowDown size={13} />
                        )
                      ) : (
                        <ArrowUpDown size={13} />
                      )}
                    </button>
                  ) : (
                    c.label
                  )}
                </th>
              ))}
              {actions && (
                <th scope="col" className="text-right sticky right-0">
                  Actions
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {loading ? (
              <tr>
                <td colSpan={visible.length + (actions ? 1 : 0)}>
                  <p role="status" className="py-8 text-center text-muted">
                    Loading records…
                  </p>
                </td>
              </tr>
            ) : data?.items.length ? (
              data.items.map((row) => (
                <tr key={row.id} className="hover:bg-slate-50">
                  {visible.map((c) => (
                    <td key={c.key}>{c.cell(row, names)}</td>
                  ))}
                  {actions && (
                    <td className="sticky right-0 bg-white">
                      <div className="flex justify-end gap-1">
                        {actions(row)}
                      </div>
                    </td>
                  )}
                </tr>
              ))
            ) : (
              <tr>
                <td
                  colSpan={visible.length + (actions ? 1 : 0)}
                  className="text-center py-12 text-muted"
                >
                  {error
                    ? "Unable to load records"
                    : activeFilters
                      ? "No matching records"
                      : "No records available"}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap gap-3 justify-between items-center p-3 text-sm">
        <span role="status">
          {data
            ? data.unfilteredCount === null
              ? data.totalCount + " matching records"
              : data.totalCount + " of " + data.unfilteredCount + " records"
            : "— records"}
        </span>
        <div className="flex items-center gap-2 flex-wrap">
          <label className="flex gap-2 items-center">
            Rows
            <select
              className="!w-auto"
              aria-label="Rows"
              value={q.pageSize}
              onChange={(e) =>
                setQ((x) => ({
                  ...x,
                  page: 1,
                  pageSize: Number(e.target.value),
                }))
              }
            >
              {(mode === "external" ? [10, 25, 50] : [10, 25, 50, 100]).map(
                (n) => (
                  <option key={n}>{n}</option>
                ),
              )}
            </select>
          </label>
          <button
            className="icon-btn"
            disabled={loading || q.page <= 1}
            aria-label="First page"
            onClick={() => changePage(1)}
          >
            <ChevronsLeft size={17} />
          </button>
          <button
            className="icon-btn"
            disabled={loading || q.page <= 1}
            aria-label="Previous page"
            onClick={() => changePage(q.page - 1)}
          >
            <ChevronLeft size={17} />
          </button>
          <span>
            Page {q.page} of {pages}
          </span>
          <button
            className="icon-btn"
            disabled={loading || q.page >= pages}
            aria-label="Next page"
            onClick={() => changePage(q.page + 1)}
          >
            <ChevronRight size={17} />
          </button>
          <button
            className="icon-btn"
            disabled={loading || q.page >= pages}
            aria-label="Last page"
            onClick={() => changePage(pages)}
          >
            <ChevronsRight size={17} />
          </button>
        </div>
      </div>
    </section>
  );
}
