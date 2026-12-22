import test from "node:test";
import assert from "node:assert/strict";
import { permitted } from "../lib/gateway.ts";

test("only allow the scoped usage report and specific Studio import action", () => {
  assert.equal(permitted("GET", "workspace/usage-reconciliation"), true);
  assert.equal(permitted("POST", "integrations/simvora/results/import"), true);
  for (const method of ["POST", "PUT", "DELETE"])
    assert.equal(permitted(method, "workspace/usage-reconciliation"), false);
  for (const method of ["GET", "PUT", "DELETE"])
    assert.equal(
      permitted(method, "integrations/simvora/results/import"),
      false,
    );
  for (const path of [
    "integrations/simvora/results",
    "integrations/simvora/results/import/other",
    "workspace/usage-reconciliation/other",
  ]) {
    assert.equal(permitted("GET", path), false);
    assert.equal(permitted("POST", path), false);
  }
});

import {
  canImportStudio,
  resultRequest,
  usageQuery,
} from "../lib/provider-workflows.ts";

const actor = {
  isService: false,
  isPartner: false,
  permissions: ["registry.read", "identity.manage", "kinematics.use"],
};

test("Studio evidence import requires a linked feature and all human permissions", () => {
  assert.equal(canImportStudio(actor, true), true);
  for (const enabled of [false, undefined])
    assert.equal(canImportStudio(actor, enabled), false);
  for (const flag of ["isService", "isPartner"])
    assert.equal(canImportStudio({ ...actor, [flag]: true }, true), false);
  for (const denied of actor.permissions)
    assert.equal(
      canImportStudio(
        {
          ...actor,
          permissions: actor.permissions.filter(
            (permission) => permission !== denied,
          ),
        },
        true,
      ),
      false,
    );
});

test("Studio import binds the exact selected project and sends no verdict or actor", () => {
  const project = {
    id: "33333333-3333-4333-8333-333333333333",
    version: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
    profileRevision: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
    lifecycle: "reviewed",
    actorId: "ignored",
    outcome: "pass",
  };
  const run = "cccccccc-cccc-4ccc-8ccc-cccccccccccc";
  assert.deepEqual(resultRequest(" " + run + " ", project.id, project), {
    projectId: project.id,
    projectVersion: project.version,
    profileRevision: project.profileRevision,
    runId: run,
  });
  for (const input of [
    "",
    "00000000-0000-0000-0000-000000000000",
    "https://example.invalid/" + run,
  ])
    assert.throws(() => resultRequest(input, project.id, project));
  assert.throws(() => resultRequest(run, run, project));
  assert.throws(() => resultRequest(run, project.id, null));
  assert.throws(() =>
    resultRequest(run, project.id, { ...project, lifecycle: "retired" }),
  );
  assert.throws(() =>
    resultRequest(run, project.id, { ...project, version: "" }),
  );
});

test("usage reconciliation uses inclusive UTC dates with a 31 day maximum", () => {
  const today = "2028-03-01";
  assert.equal(
    usageQuery(today, today, today),
    "from=2028-03-01&to=2028-03-01",
  );
  assert.equal(
    usageQuery("2028-01-31", today, today),
    "from=2028-01-31&to=2028-03-01",
  );
  for (const [from, to] of [
    ["2028-02-30", today],
    ["2028-01-30", today],
    ["2028-02-29", "2028-02-28"],
    [today, "2028-03-02"],
    ["", today],
  ])
    assert.throws(() => usageQuery(from, to, today));
});

test("vision and operations routes permit only explicit resource actions", () => {
  const id = "11111111-1111-4111-8111-111111111111";
  for (const [method, path] of [
    ["GET", "vision-releases"],
    ["POST", "vision-releases"],
    ["PUT", "vision-releases/" + id],
    ["GET", "vision-releases/" + id],
    ["POST", "vision-releases/" + id + "/transition"],
    ["GET", "vision-releases/" + id + "/selection"],
    ["GET", "workspace/provider-recovery"],
    ["POST", "workspace/audit-export"],
  ])
    assert.equal(permitted(method, path), true);
  for (const [method, path] of [
    ["DELETE", "vision-releases/" + id],
    ["POST", "vision-releases/" + id + "/selection"],
    ["GET", "vision-releases/not-a-guid"],
    ["POST", "workspace/provider-recovery"],
    ["GET", "workspace/audit-export"],
    ["POST", "workspace/audit-export/" + id],
  ])
    assert.equal(permitted(method, path), false);
});

test("operational alert settings expose only the exact scoped read and update routes", () => {
  assert.equal(permitted("GET", "workspace/operational-alerts"), true);
  assert.equal(permitted("PUT", "workspace/operational-alerts"), true);
  for (const method of ["POST", "DELETE", "PATCH"])
    assert.equal(permitted(method, "workspace/operational-alerts"), false);
  assert.equal(
    permitted(
      "GET",
      "workspace/operational-alerts/" + "33333333-3333-4333-8333-333333333333",
    ),
    false,
  );
});

test("gateway release routes expose authorized management only, not device acknowledgements", () => {
  const id = "33333333-3333-4333-8333-333333333333";
  for (const path of [
    "edge-releases",
    "edge-releases/" + id,
    "edge-releases/gateway/" + id,
  ])
    assert.equal(permitted("GET", path), true);
  assert.equal(permitted("POST", "edge-releases"), true);
  for (const [method, path] of [
    ["POST", "edge-releases/" + id],
    ["DELETE", "edge-releases/" + id],
    ["PUT", "edge-releases/" + id],
    ["GET", "edge-releases/gateway/not-a-guid"],
    ["POST", "edge/configuration/acknowledgement"],
  ])
    assert.equal(permitted(method, path), false);
});

test("health and catalog export expose only exact authorized BFF methods", () => {
  const id = "11111111-1111-4111-8111-111111111111";
  assert.equal(permitted("GET", "workspace/health-summary"), true);
  assert.equal(
    permitted("POST", "platform/organizations/" + id + "/catalog-export"),
    true,
  );
  assert.equal(permitted("POST", "workspace/health-summary"), false);
  assert.equal(
    permitted("GET", "platform/organizations/" + id + "/catalog-export"),
    false,
  );
  assert.equal(
    permitted("POST", "platform/organizations/not-a-guid/catalog-export"),
    false,
  );
});
