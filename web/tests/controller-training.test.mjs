import { test } from "node:test";
import assert from "node:assert/strict";
import {
  normalizedInput,
  addSample,
  exportTrace,
  MAX_SAMPLES,
  TRAINING_DURATION_MS,
  eligibleGamepad,
} from "../lib/controller-training.ts";

test("normalize only finite four-axis and bounded 16 button input", () => {
  assert.deepEqual(
    normalizedInput(
      [Infinity, 2, -2, 0.25, 0.5],
      [
        { pressed: true },
        { pressed: false },
        { pressed: true },
        ...Array(20).fill({ pressed: true }),
      ],
    ),
    {
      axes: [0, 1, -1, 0.25],
      buttons: [0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
    },
  );
  assert.deepEqual(normalizedInput([], [{ pressed: 1 }]), {
    axes: [0, 0, 0, 0],
    buttons: [],
  });
});

test("only selected standard connected gamepad input is eligible", () => {
  const pad = {
    connected: true,
    index: 4,
    mapping: "standard",
    axes: [0, 0, 0, 0],
    buttons: Array(16).fill({ pressed: false }),
  };
  assert.equal(eligibleGamepad(pad, 4), true);
  assert.equal(eligibleGamepad({ ...pad, connected: false }, 4), false);
  assert.equal(eligibleGamepad({ ...pad, mapping: "" }, 4), false);
  assert.equal(eligibleGamepad({ ...pad, axes: [0, 0] }, 4), false);
  assert.equal(eligibleGamepad(pad, 2), false);
  assert.equal(eligibleGamepad(null, 4), false);
});

test("recording samples are monotonic and bounded, trace is never measured telemetry", () => {
  const input = normalizedInput([0.2, 0, 0, 0], []);
  let samples = [];
  samples = addSample(samples, 0, input);
  samples = addSample(samples, 50, input);
  assert.equal(addSample(samples, 49, input), samples);
  assert.equal(addSample(samples, TRAINING_DURATION_MS + 1, input), samples);
  let many = [];
  for (let i = 0; i < MAX_SAMPLES + 5; i++)
    many = addSample(many, i * 25, input);
  assert.equal(many.length, MAX_SAMPLES);
  const trace = exportTrace(
    "virtual",
    "2026-12-20T00:00:00.000Z",
    "operator-stop",
    samples,
  );
  assert.equal(trace.schemaVersion, 1);
  assert.equal(trace.provenance, "virtual-controller-training");
  assert.equal(trace.source, "virtual");
  assert.equal(trace.samples.length, 2);
  assert.deepEqual(trace.samples[1].axes, [0.2, 0, 0, 0]);
  assert.equal(trace.samples[1].offsetMs, 50);
});
