// Historical playback clock: only select an existing observation, never interpolate.
type Offset = { offsetMilliseconds: number };
export function playbackIndex(
  entries: readonly Offset[],
  elapsedMilliseconds: number,
): number {
  let lo = 0,
    hi = entries.length;
  while (lo < hi) {
    const mid = Math.floor((lo + hi) / 2);
    if (entries[mid].offsetMilliseconds <= elapsedMilliseconds) lo = mid + 1;
    else hi = mid;
  }
  return lo - 1;
}
export function playbackTime(
  origin: number,
  elapsed: number,
  speed: number,
  duration: number,
): number {
  return Math.min(duration, Math.max(0, origin + Math.max(0, elapsed) * speed));
}
