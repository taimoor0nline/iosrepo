import test from "node:test";
import assert from "node:assert/strict";
import { blockerLabel, statusLabel } from "../lib/pilot.ts";

test("an earlier approval is distinguished from the current evidence status", () => {
  const approved = { state: "documented", blockers: [] };
  assert.equal(statusLabel(approved, false), "Documentation approved");
  const stale = { ...approved, blockers: ["evidence-changed"] };
  assert.equal(statusLabel(stale, false), "Previous approval needs review");
  assert.equal(statusLabel(stale, true), "يلزم مراجعة الاعتماد السابق");
  assert.equal(
    statusLabel({ state: "onboarding", blockers: ["project-review"] }, false),
    "Onboarding",
  );
});

test("blocker details identify missing checklist categories in both languages", () => {
  const code = "checklist:owner-authorization";
  assert.match(blockerLabel(code, false), /owner authorization/);
  assert.match(blockerLabel(code, true), /تفويض المالك/);
  assert.match(blockerLabel("case:site", true), /اختبار الموقع/);
  assert.equal(blockerLabel("other-gate", true), "other-gate");
});
