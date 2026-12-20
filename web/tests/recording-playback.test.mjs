import { test } from "node:test";
import assert from "node:assert/strict";
import { playbackIndex, playbackTime } from "../lib/recording-playback.ts";

test("recorded sample timing is ordered without interpolating or inventing observations", () => {
  const entries = [0, 5000, 5000, 15000].map((offsetMilliseconds) => ({
    offsetMilliseconds,
  }));
  assert.equal(playbackIndex([], 0), -1);
  assert.equal(playbackIndex(entries, 0), 0);
  assert.equal(playbackIndex(entries, 4999), 0);
  assert.equal(playbackIndex(entries, 5000), 2);
  assert.equal(playbackIndex(entries, 15000), 3);
  assert.equal(playbackIndex(entries, 99999), 3);
  assert.equal(playbackTime(5000, 1000, 10, 15000), 15000);
  assert.equal(playbackTime(5000, 200, 10, 15000), 7000);
  assert.equal(playbackTime(0, -100, 10, 15000), 0);
});
