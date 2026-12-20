import test from "node:test";
import assert from "node:assert/strict";
import { defaults, dayBoundary, queryString } from "../lib/query.ts";
import { permitted, safeOrigin } from "../lib/gateway.ts";
test("full selected end day, DST and independent dates", () => {
  process.env.TZ = "America/New_York";
  assert.equal(dayBoundary("2026-03-08"), "2026-03-08T05:00:00.000Z");
  assert.equal(dayBoundary("2026-03-08", true), "2026-03-09T04:00:00.000Z");
  const p = new URLSearchParams(
    queryString({
      ...defaults("name"),
      createdFrom: "2026-03-08",
      createdTo: "2026-03-08",
      updatedTo: "2026-04-01",
      createdBy: "actor",
    }),
  );
  assert.equal(p.get("createdToExclusive"), "2026-03-09T04:00:00.000Z");
  assert.equal(p.get("updatedToExclusive"), "2026-04-02T04:00:00.000Z");
  assert.equal(p.get("createdBy"), "actor");
  assert.throws(() =>
    queryString({
      ...defaults("name"),
      createdFrom: "2026-04-01",
      createdTo: "2026-03-01",
    }),
  );
});
test("pagination and sort use server parameters", () => {
  const p = new URLSearchParams(
    queryString({
      ...defaults("name"),
      page: 2,
      pageSize: 50,
      sortDirection: "desc",
      search: "term&other",
    }),
  );
  assert.equal(p.get("page"), "2");
  assert.equal(p.get("search"), "term&other");
  assert.equal(p.get("sortDirection"), "desc");
});
test("BFF allowlist and CSRF reject untrusted paths and origins", () => {
  assert.equal(permitted("POST", "identity/login"), true);
  assert.equal(permitted("POST", "assets"), false);
  assert.equal(permitted("GET", "../../openapi"), false);
  assert.equal(permitted("GET", "email/deliveries"), true);
  assert.equal(
    safeOrigin("POST", "https://evil.test", "https://app.test"),
    false,
  );
  assert.equal(safeOrigin("DELETE", null, "https://app.test"), false);
  assert.equal(safeOrigin("PUT", "https://app.test", "https://app.test"), true);
});
