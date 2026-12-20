"use client";
import { createContext, useContext, useState, type ReactNode } from "react";
import type { Query } from "../lib/query";

export type TableViewState = {
  query: Query;
  draft: Query;
  advanced: boolean;
  hidden: string[];
};
const TableStateContext = createContext<Map<string, TableViewState> | null>(
  null,
);
export function TableStateProvider({ children }: { children: ReactNode }) {
  // Memory only, scoped to the signed-in shell. Nothing is retained in browser storage or URLs.
  const [cache] = useState(() => new Map<string, TableViewState>());
  return (
    <TableStateContext.Provider value={cache}>
      {children}
    </TableStateContext.Provider>
  );
}
export function useTableStateCache() {
  return useContext(TableStateContext);
}
