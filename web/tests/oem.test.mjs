import assert from "node:assert/strict";
import test from "node:test";
import { permitted, requestLimit } from "../lib/gateway.ts";
import { readOemFile, validateOem } from "../lib/oem.ts";

const base = "equipment-profiles/33333333-3333-4333-8333-333333333333/oem";
const parameter = {
  key: "shaft.rating",
  label: "Rating",
  type: "number",
  value: "9007199254740993.05",
  unit: "rpm",
};
const signal = {
  key: "oil",
  label: "درجة حرارة",
  protocol: "custom.bus",
  sourceRef: "Sensor A",
  unit: "°C",
  settings: '{"register":32,"scale":0.001}',
};
const data = { parameters: [parameter], signals: [signal] };

test("gateway exposes only scoped OEM documentation operations", () => {
  assert.ok(permitted("GET", base));
  assert.ok(permitted("POST", base));
  assert.ok(permitted("GET", base + "/export"));
  assert.ok(requestLimit("POST", base) >= 65536);
  for (const [method, path] of [
    ["PUT", base],
    ["POST", base + "/export"],
    ["POST", base + "/write"],
    ["GET", "equipment-profiles/all/oem"],
  ])
    assert.equal(permitted(method, path), false);
});

test("OEM import keeps decimal text, Unicode and custom protocol settings, without approval or scope", () => {
  const exported = {
    ...data,
    kind: "oem-documentation",
    schemaVersion: 1,
    readOnly: true,
    profileId: "other",
    revision: 8,
    approvalReference: "old",
  };
  assert.deepEqual(readOemFile(JSON.stringify(exported)), data);
  assert.deepEqual(readOemFile(JSON.stringify(data)), data);
  assert.throws(() =>
    readOemFile(JSON.stringify({ ...exported, schemaVersion: 2 })),
  );
  assert.throws(() =>
    readOemFile(
      JSON.stringify({ ...data, parameters: [{ ...parameter, value: 1 }] }),
    ),
  );
  assert.throws(() =>
    readOemFile(
      JSON.stringify({ ...data, signals: [{ ...signal, write: true }] }),
    ),
  );
});

test("OEM drafts validate types, duplicate keys, nesting, bounds and credential fields", () => {
  for (const edit of [
    { key: "OiL" },
    { key: "access_token" },
    { key: "123invalid" },
    { label: "   " },
    { type: "boolean", value: "yes" },
    { type: "number", value: "1 volts" },
    { type: "string" },
    { type: "json", value: "{" },
    { type: "json", value: '{"a":[{"Private-Key":"x"}]}' },
    { type: "json", value: "[".repeat(9) + "0" + "]".repeat(9) },
    { type: "text", value: "x".repeat(4097) },
  ])
    assert.throws(() =>
      validateOem({ ...data, parameters: [{ ...parameter, ...edit }] }),
    );
  assert.throws(() => validateOem({ parameters: [], signals: [] }));
  assert.throws(() =>
    validateOem({ ...data, signals: [{ ...signal, settings: "[]" }] }),
  );
  assert.throws(() =>
    validateOem({
      ...data,
      signals: [{ ...signal, settings: '{"auth":{"API.Key":"x"}}' }],
    }),
  );
  assert.throws(() =>
    validateOem({
      parameters: Array.from({ length: 20 }, (_, i) => ({
        ...parameter,
        key: "p" + i,
        type: "text",
        value: "v".repeat(4000),
      })),
      signals: [],
    }),
  );
  validateOem({
    parameters: [{ ...parameter, type: "boolean", value: "false" }],
    signals: [],
  });
  validateOem({ parameters: [], signals: [signal] });
});

test("protocol comparison is case-insensitive but source references remain distinct", () => {
  const mapping = { ...signal, key: "other", protocol: "CUSTOM.bus" };
  assert.throws(() =>
    validateOem({ parameters: [], signals: [signal, mapping] }),
  );
  validateOem({
    parameters: [],
    signals: [signal, { ...mapping, sourceRef: "sensor a" }],
  });
});
