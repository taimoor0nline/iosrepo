import test from "node:test";
import assert from "node:assert/strict";
import { defaults, dayBoundary, queryString } from "../lib/query.ts";
import { permitted, safeOrigin, requestLimit } from "../lib/gateway.ts";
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
  assert.equal(permitted("DELETE", "assets"), false);
  assert.equal(permitted("GET", "../../openapi"), false);
  assert.equal(permitted("GET", "email/deliveries"), true);
  assert.equal(
    safeOrigin("POST", "https://evil.test", "https://app.test"),
    false,
  );
  assert.equal(safeOrigin("DELETE", null, "https://app.test"), false);
  assert.equal(safeOrigin("PUT", "https://app.test", "https://app.test"), true);
});
test("gateway BFF allows administrators but never proxies device credentials", () => {
  assert.equal(permitted("GET", "edge-management"), true);
  assert.equal(permitted("GET", "edge-management/settings"), true);
  assert.equal(
    permitted(
      "POST",
      "edge-management/11111111-1111-4111-8111-111111111111/enrollment",
    ),
    true,
  );
  assert.equal(permitted("POST", "edge/enroll"), false);
  assert.equal(permitted("GET", "edge/configuration"), false);
  assert.equal(permitted("POST", "edge/heartbeat"), false);
});
test("channel approvals are proxied but the device observation surface is not", () => {
  const id = "11111111-1111-4111-8111-111111111111";
  assert.equal(permitted("GET", "channels"), true);
  assert.equal(permitted("POST", "channels"), true);
  assert.equal(permitted("POST", "channels/" + id + "/approve"), true);
  assert.equal(permitted("POST", "channels/" + id + "/retire"), true);
  assert.equal(permitted("PUT", "channels/" + id), false);
  assert.equal(permitted("GET", "edge/channels"), false);
  assert.equal(permitted("POST", "edge/observations"), false);
});
test("observation history queries use observed UTC ranges and never actor edits", () => {
  const p = new URLSearchParams(
    queryString(
      {
        ...defaults("observedAt"),
        createdFrom: "2026-03-07",
        createdTo: "2026-03-08",
        updatedFrom: "2026-01-01",
        createdBy: "actor",
        status: "uncertain",
        search: "TEMP",
      },
      "observations",
    ),
  );
  assert.equal(p.get("observedFrom"), dayBoundary("2026-03-07"));
  assert.equal(p.get("observedToExclusive"), dayBoundary("2026-03-08", true));
  assert.equal(p.has("createdFrom"), false);
  assert.equal(p.has("updatedFrom"), false);
  assert.equal(p.has("createdBy"), false);
  assert.equal(p.get("status"), "uncertain");
  assert.equal(permitted("GET", "observations"), true);
  assert.equal(permitted("POST", "observations"), false);
});

test("asset management permits only reviewed registry mutation paths", () => {
  const id = "11111111-1111-4111-8111-111111111111";
  assert.equal(permitted("POST", "assets"), true);
  assert.equal(permitted("PUT", "assets/" + id), true);
  assert.equal(permitted("POST", "assets/" + id + "/archive"), true);
  assert.equal(permitted("DELETE", "assets/" + id), false);
  assert.equal(permitted("POST", "assets/" + id + "/command"), false);
});

test("external catalog uses only supported search and bounded read-only routes", () => {
  const p = new URLSearchParams(
    queryString(
      {
        ...defaults("title"),
        search: "motor & rotor",
        page: 2,
        status: "active",
        createdFrom: "2026-01-01",
        createdBy: "actor",
      },
      "external",
    ),
  );
  assert.equal(p.get("page"), "2");
  assert.equal(p.get("search"), "motor & rotor");
  assert.equal(p.has("createdFrom"), false);
  assert.equal(p.has("status"), false);
  assert.equal(p.has("createdBy"), false);
  assert.equal(permitted("GET", "integrations/simvora/capabilities"), true);
  assert.equal(permitted("GET", "integrations/simvora/catalog"), true);
  assert.equal(permitted("POST", "integrations/simvora/catalog"), false);
  assert.equal(permitted("GET", "integrations/simvora/launch"), false);
  assert.equal(permitted("POST", "integrations/simvora/launches"), true);
  assert.equal(permitted("GET", "integrations/simvora/launches"), false);
  assert.equal(permitted("POST", "integrations/simvora/results"), false);
});

test("telemetry recording is read-only through the BFF", () => {
  assert.equal(permitted("GET", "observations/recording"), true);
  assert.equal(permitted("POST", "observations/recording"), false);
  assert.equal(permitted("POST", "edge/observations"), false);
});

test("equipment profiles allow only the scoped management workflow", () => {
  const id = "11111111-1111-4111-8111-111111111111";
  assert.equal(permitted("GET", "equipment-profiles"), true);
  assert.equal(permitted("POST", "equipment-profiles"), true);
  assert.equal(permitted("PUT", "equipment-profiles/" + id), true);
  assert.equal(
    permitted("POST", "equipment-profiles/" + id + "/approve"),
    true,
  );
  assert.equal(permitted("POST", "equipment-profiles/" + id + "/reuse"), true);
  assert.equal(permitted("GET", "equipment-profiles/" + id + "/reuse"), false);
  assert.equal(permitted("DELETE", "equipment-profiles/" + id), false);
  assert.equal(
    permitted("POST", "equipment-profiles/" + id + "/command"),
    false,
  );
});

test("scoped asset location and retention routes are allowed, not generic mutation", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(permitted("PUT", "assets/" + id + "/location"), true);
  assert.equal(permitted("GET", "telemetry-retention/status"), true);
  assert.equal(
    permitted("PUT", "telemetry-retention/" + id + "/schedule"),
    true,
  );
  assert.equal(
    permitted("POST", "telemetry-retention/" + id + "/schedule"),
    false,
  );
  assert.equal(permitted("PUT", "assets/" + id + "/operation"), false);
});

test("stored evidence routes are restricted to firmware and validation", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(
    permitted("GET", "engineering/validation/" + id + "/artifact"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/firmware/" + id + "/artifact"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/artifact"),
    false,
  );
  assert.equal(
    permitted("DELETE", "engineering/validation/" + id + "/artifact"),
    false,
  );
});

test("external result import and verified artifact download are narrowly scoped", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(permitted("POST", "engineering/validation/import-result"), true);
  assert.equal(permitted("POST", "engineering/project/import-result"), false);
  assert.equal(
    permitted("GET", "engineering/validation/" + id + "/artifact/download"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/validation/" + id + "/artifact/download"),
    false,
  );
  assert.equal(
    permitted("GET", "engineering/project/" + id + "/artifact/download"),
    false,
  );
});
test("trend report is read only through the gateway", () => {
  assert.equal(permitted("GET", "observations/trend"), true);
  assert.equal(permitted("POST", "observations/trend"), false);
});

test("channel template reuse remains a named scoped route", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(permitted("POST", "channels/" + id + "/reuse"), true);
  assert.equal(permitted("PUT", "channels/" + id + "/reuse"), false);
});
test("commercial verification is read-only through the BFF", () => {
  assert.equal(permitted("GET", "workspace/commercial-status"), true);
  assert.equal(permitted("POST", "workspace/commercial-status"), false);
  assert.equal(permitted("PUT", "workspace/commercial-status"), false);
});
test("public password recovery can only request by POST", () => {
  assert.equal(permitted("POST", "identity/password/recovery-request"), true);
  assert.equal(permitted("GET", "identity/password/recovery-request"), false);
});
test("telemetry capacity diagnostics are read-only", () => {
  assert.equal(permitted("GET", "telemetry-retention/capacity"), true);
  assert.equal(permitted("POST", "telemetry-retention/capacity"), false);
});

test("pilot workflow permits only project-scoped reads and transitions", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  const path = "engineering/project/" + id + "/pilot-workflow";
  for (const method of ["GET", "POST"]) {
    assert.equal(permitted(method, path), true);
    assert.equal(permitted(method, path.replace(id, "invalid")), false);
    assert.equal(
      permitted(method, path.replace("project", "validation")),
      false,
    );
    assert.equal(permitted(method, path + "/command"), false);
  }
  for (const method of ["PUT", "PATCH", "DELETE"])
    assert.equal(permitted(method, path), false);
});

test("pilot report and virtual-only rehearsal routes are narrowly scoped", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(
    permitted("GET", "engineering/project/" + id + "/pilot-evidence"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/pilot-evidence"),
    false,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/run-rehearsal"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/command"),
    false,
  );
  assert.equal(
    permitted("POST", "engineering/validation/" + id + "/run-rehearsal"),
    false,
  );
});

test("handover, calibration and checklist reuse routes remain narrowly scoped", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(
    permitted("GET", "engineering/project/" + id + "/handover-package"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/handover-package"),
    false,
  );
  assert.equal(
    permitted("POST", "engineering/robot-model/" + id + "/record-calibration"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/record-calibration"),
    false,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/reuse-checklist"),
    true,
  );
  assert.equal(
    permitted("GET", "engineering/project/" + id + "/reuse-checklist"),
    false,
  );
});

test("validation case links and enlarged evidence requests are narrowly scoped", () => {
  const id = "12345678-1234-1234-1234-123456789abc";
  assert.equal(permitted("GET", "engineering/test-case"), true);
  assert.equal(
    permitted("POST", "engineering/test-case/" + id + "/review"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/validation/" + id + "/link-test-case"),
    true,
  );
  assert.equal(
    permitted("POST", "engineering/project/" + id + "/link-test-case"),
    false,
  );
  assert.equal(
    requestLimit("POST", "engineering/validation/" + id + "/artifact"),
    1536 * 1024,
  );
  assert.equal(
    requestLimit("POST", "engineering/firmware/" + id + "/artifact"),
    1536 * 1024,
  );
  assert.equal(
    requestLimit("POST", "engineering/validation/import-result"),
    32768,
  );
  assert.equal(requestLimit("PUT", "engineering/validation/" + id), 32768);
});

test("local capture usage report is read only", () => {
  assert.equal(permitted("GET", "workspace/capture-usage"), true);
  assert.equal(permitted("POST", "workspace/capture-usage"), false);
});
