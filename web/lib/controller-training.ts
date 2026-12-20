// Local input records only; deliberately no command, robot, gateway or network adapter.
export const TRAINING_DURATION_MS = 60_000;
export const SAMPLE_INTERVAL_MS = 50;
export const MAX_SAMPLES = TRAINING_DURATION_MS / SAMPLE_INTERVAL_MS;
export type TrainingInput = { axes: number[]; buttons: number[] };
export type TrainingSample = TrainingInput & { offsetMs: number };
export type TrainingSource = "virtual" | "browser-gamepad";
export type StopReason =
  "operator-stop" | "limit" | "lost-focus" | "disconnected";
export type TrainingTrace = {
  schemaVersion: 1;
  provenance: "virtual-controller-training";
  source: TrainingSource;
  startedAt: string;
  stopReason: StopReason;
  samples: TrainingSample[];
};
const limit = (value: unknown) =>
  typeof value === "number" && Number.isFinite(value)
    ? Math.max(-1, Math.min(1, value))
    : 0;
export function normalizedInput(
  axes: readonly number[],
  buttons: readonly { pressed: unknown }[],
): TrainingInput {
  return {
    axes: Array.from({ length: 4 }, (_, i) => limit(axes[i])),
    buttons: Array.from(
      { length: Math.min(buttons.length, 16) },
      (_, i) => i,
    ).filter((i) => buttons[i]?.pressed === true),
  };
}
export function eligibleGamepad(
  pad: Gamepad | null | undefined,
  index: number,
): pad is Gamepad {
  return (
    !!pad &&
    pad.connected &&
    pad.index === index &&
    pad.mapping === "standard" &&
    pad.axes.length >= 4 &&
    pad.buttons.length >= 16
  );
}
export function addSample(
  samples: TrainingSample[],
  offsetMs: number,
  input: TrainingInput,
): TrainingSample[] {
  const previous = samples.at(-1)?.offsetMs ?? -1;
  if (
    !Number.isSafeInteger(offsetMs) ||
    offsetMs < 0 ||
    offsetMs > TRAINING_DURATION_MS ||
    offsetMs <= previous ||
    samples.length >= MAX_SAMPLES
  )
    return samples;
  return [
    ...samples,
    { offsetMs, axes: input.axes.slice(), buttons: input.buttons.slice() },
  ];
}
export function exportTrace(
  source: TrainingSource,
  startedAt: string,
  stopReason: StopReason,
  samples: TrainingSample[],
): TrainingTrace {
  return {
    schemaVersion: 1,
    provenance: "virtual-controller-training",
    source,
    startedAt,
    stopReason,
    samples: samples.slice(),
  };
}
