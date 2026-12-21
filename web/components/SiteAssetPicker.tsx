"use client";

import { useEffect, useState } from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { api, type Page } from "../lib/api";
import { ErrorState, Field } from "./Ui";

type Option = { id: string; code: string; name: string };

export function SiteAssetPicker({
  site,
  selected,
  change,
}: {
  site: string;
  selected: string[];
  change: (ids: string[]) => void;
}) {
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<{
    query: string;
    data?: Page<Option>;
    error?: string;
  }>();
  const query = new URLSearchParams({
    siteId: site,
    search,
    page: String(page),
    pageSize: "10",
    sortBy: "code",
  }).toString();

  useEffect(() => {
    const controller = new AbortController();
    const timer = setTimeout(() => {
      api<Page<Option>>(
        "workspace/site-assets?" + query,
        "GET",
        undefined,
        controller.signal,
      )
        .then((data) => {
          if (!controller.signal.aborted) setResult({ query, data });
        })
        .catch((error) => {
          if (!controller.signal.aborted)
            setResult({ query, error: error.message });
        });
    }, 180);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [query]);

  const current = result?.query === query ? result : undefined;
  const data = current?.data;
  const pages = data
    ? Math.max(1, Math.ceil(data.totalCount / data.pageSize))
    : 1;
  return (
    <fieldset className="grid gap-3 min-w-0 md:col-span-2">
      <legend className="font-semibold mb-2">Allowed assets</legend>
      <Field label="Find assets by name or code">
        <input
          maxLength={100}
          value={search}
          onChange={(e) => {
            setSearch(e.target.value);
            setPage(1);
          }}
        />
      </Field>
      <p className="text-sm text-muted" role="status">
        {selected.length === 0
          ? "No assets selected. Saving this grant blocks all assets at this site."
          : selected.length + " of 256 assets selected across all pages."}
      </p>
      {current?.error ? (
        <ErrorState error={current.error} />
      ) : !data ? (
        <p role="status">Loading site assets…</p>
      ) : (
        <>
          {data.items.length ? (
            <div className="border border-line divide-y divide-line rounded-md">
              {data.items.map((item) => {
                const checked = selected.includes(item.id);
                return (
                  <label
                    key={item.id}
                    className="flex items-center gap-3 px-3 py-2"
                  >
                    <input
                      type="checkbox"
                      checked={checked}
                      disabled={!checked && selected.length >= 256}
                      onChange={() =>
                        change(
                          checked
                            ? selected.filter((id) => id !== item.id)
                            : [...selected, item.id],
                        )
                      }
                    />
                    <span className="break-words min-w-0">
                      {item.name} ({item.code})
                    </span>
                  </label>
                );
              })}
            </div>
          ) : (
            <p>No matching assets at this site.</p>
          )}
          {pages > 1 && (
            <div className="flex items-center justify-end gap-3">
              <button
                type="button"
                className="icon-btn"
                aria-label="Previous assets"
                disabled={page <= 1}
                onClick={() => setPage(page - 1)}
              >
                <ChevronLeft size={16} />
              </button>
              <span>
                Page {page} of {pages}
              </span>
              <button
                type="button"
                className="icon-btn"
                aria-label="Next assets"
                disabled={page >= pages}
                onClick={() => setPage(page + 1)}
              >
                <ChevronRight size={16} />
              </button>
            </div>
          )}
        </>
      )}
    </fieldset>
  );
}
