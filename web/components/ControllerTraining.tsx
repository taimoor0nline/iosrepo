"use client";
import { useCallback, useEffect, useRef, useState } from "react";
import { Download, Play, Square, RefreshCw, Gamepad2 } from "lucide-react";
import { ErrorState, Field, PageHeader } from "./Ui";
import {
  addSample,
  eligibleGamepad,
  exportTrace,
  MAX_SAMPLES,
  normalizedInput,
  SAMPLE_INTERVAL_MS,
  TRAINING_DURATION_MS,
  type StopReason,
  type TrainingInput,
  type TrainingSample,
  type TrainingSource,
  type TrainingTrace,
} from "../lib/controller-training";
const neutral = () => normalizedInput([], []);
const names = ["Left X", "Left Y", "Right X", "Right Y"];
function gamepads(): Gamepad[] {
  try {
    return Array.from(navigator.getGamepads?.() ?? []).filter(
      (pad): pad is Gamepad => pad !== null && eligibleGamepad(pad, pad.index),
    );
  } catch {
    return [];
  }
}
interface ActiveCapture {
  startedAt: string;
  start: number;
  source: TrainingSource;
  padIndex: number;
  padId?: string;
  timer: ReturnType<typeof setInterval> | null;
  samples: TrainingSample[];
}
export default function ControllerTraining() {
  const [source, setSource] = useState<TrainingSource>("virtual");
  const [indices, setIndices] = useState<number[]>([]),
    [index, setIndex] = useState("");
  const [virtual, setVirtual] = useState<TrainingInput>(neutral),
    virtualRef = useRef<TrainingInput>(neutral());
  const [current, setCurrent] = useState<TrainingInput>(neutral),
    [count, setCount] = useState(0);
  const [recording, setRecording] = useState(false),
    [trace, setTrace] = useState<TrainingTrace | null>(null),
    [position, setPosition] = useState(0);
  const [message, setMessage] = useState(""),
    [error, setError] = useState("");
  const active = useRef<ActiveCapture | null>(null);
  const stop = useCallback((reason: StopReason) => {
    const captured = active.current;
    if (!captured) return;
    active.current = null;
    if (captured.timer !== null) clearInterval(captured.timer);
    const finished = exportTrace(
      captured.source,
      captured.startedAt,
      reason,
      captured.samples,
    );
    setTrace(finished);
    setPosition(0);
    setCurrent(neutral());
    setRecording(false);
    virtualRef.current = neutral();
    setVirtual(neutral());
    setMessage(
      {
        "operator-stop": "Recording stopped.",
        limit: "Recording limit reached.",
        "lost-focus": "Recording stopped because the browser lost focus.",
        disconnected:
          "Recording stopped because the selected gamepad disconnected.",
      }[reason],
    );
  }, []);
  useEffect(() => {
    const blur = () => stop("lost-focus");
    const visibility = () => {
      if (document.visibilityState !== "visible") stop("lost-focus");
    };
    const disconnect = (e: GamepadEvent) => {
      if (
        active.current?.source === "browser-gamepad" &&
        active.current.padIndex === e.gamepad.index
      )
        stop("disconnected");
    };
    window.addEventListener("blur", blur);
    document.addEventListener("visibilitychange", visibility);
    window.addEventListener("gamepaddisconnected", disconnect);
    return () => {
      window.removeEventListener("blur", blur);
      document.removeEventListener("visibilitychange", visibility);
      window.removeEventListener("gamepaddisconnected", disconnect);
      const timer = active.current?.timer;
      if (timer != null) clearInterval(timer);
      active.current = null;
    };
  }, [stop]);
  function scan() {
    const pads = gamepads().map((p) => p.index);
    setIndices(pads);
    setIndex(
      pads.includes(Number(index)) && index !== ""
        ? index
        : pads.length === 1
          ? String(pads[0])
          : "",
    );
    setError(
      pads.length
        ? ""
        : "No standard gamepad detected. Connect a controller, press a button, then scan again, or use virtual controls.",
    );
  }
  function start() {
    if (active.current) return;
    setError("");
    setMessage("");
    if (document.visibilityState !== "visible" || !document.hasFocus()) {
      setError("Keep the browser tab visible and focused to record.");
      return;
    }
    const pad =
      source === "browser-gamepad" && index !== ""
        ? gamepads().find((x) => x.index === Number(index))
        : undefined;
    if (source === "browser-gamepad" && !pad) {
      setError("Scan for and select a compatible gamepad first.");
      return;
    }
    const capture: ActiveCapture = {
      startedAt: new Date().toISOString(),
      start: performance.now(),
      source,
      padIndex: pad?.index ?? -1,
      padId: pad?.id,
      timer: null,
      samples: [],
    };
    active.current = capture;
    setTrace(null);
    setCount(0);
    setPosition(0);
    setRecording(true);
    function tick() {
      if (active.current !== capture) return;
      if (document.visibilityState !== "visible" || !document.hasFocus()) {
        stop("lost-focus");
        return;
      }
      const offset = Math.floor(performance.now() - capture.start);
      if (
        offset > TRAINING_DURATION_MS ||
        capture.samples.length >= MAX_SAMPLES
      ) {
        stop("limit");
        return;
      }
      let input = virtualRef.current;
      if (capture.source === "browser-gamepad") {
        const actual = gamepads().find(
          (x) => x.index === capture.padIndex && x.id === capture.padId,
        );
        if (!actual) {
          stop("disconnected");
          return;
        }
        input = normalizedInput(actual.axes, actual.buttons);
      }
      capture.samples = addSample(capture.samples, offset, input);
      setCurrent(input);
      setCount(capture.samples.length);
    }
    capture.timer = setInterval(tick, SAMPLE_INTERVAL_MS);
    tick();
  }
  function changeAxis(i: number, value: number) {
    const next = {
      ...virtualRef.current,
      axes: virtualRef.current.axes.map((x, j) => (j === i ? value : x)),
    };
    virtualRef.current = next;
    setVirtual(next);
  }
  function changeButton(pressed: boolean) {
    const next = { ...virtualRef.current, buttons: pressed ? [0] : [] };
    virtualRef.current = next;
    setVirtual(next);
  }
  function download() {
    if (!trace || !trace.samples.length) return;
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(trace, null, 2)], { type: "application/json" }),
    );
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = "axonforge-virtual-controller-training.json";
    anchor.click();
    URL.revokeObjectURL(url);
  }
  const shown = recording ? current : (trace?.samples[position] ?? neutral());
  return (
    <>
      <PageHeader title="Controller training" />
      <p className="mb-4 text-sm text-muted">
        Rehearse controller inputs in the browser. Records are local training
        input only; they never operate a robot, transmit commands, or become
        measured telemetry.
      </p>
      <div className="grid lg:grid-cols-2 gap-4">
        <section className="panel p-5 grid gap-4">
          <div className="flex items-center gap-2">
            <Gamepad2 size={20} />
            <h2 className="font-semibold">Input source</h2>
          </div>
          <Field label="Input source">
            <select
              disabled={recording}
              value={source}
              onChange={(e) => {
                setSource(e.target.value as TrainingSource);
                setError("");
              }}
            >
              <option value="virtual">Virtual controls</option>
              <option value="browser-gamepad">Standard browser gamepad</option>
            </select>
          </Field>
          {source === "browser-gamepad" ? (
            <div className="grid gap-2">
              <button
                type="button"
                className="btn"
                disabled={recording}
                onClick={scan}
              >
                <RefreshCw size={16} /> Scan controllers
              </button>
              <Field label="Gamepad">
                <select
                  value={index}
                  disabled={recording}
                  onChange={(e) => setIndex(e.target.value)}
                >
                  <option value="">Select controller</option>
                  {indices.map((i) => (
                    <option key={i} value={i}>
                      Standard gamepad {i + 1}
                    </option>
                  ))}
                </select>
              </Field>
            </div>
          ) : (
            <div className="grid gap-3">
              {names.map((name, i) => (
                <Field key={name} label={name}>
                  <input
                    type="range"
                    min={-1}
                    max={1}
                    step={0.05}
                    value={virtual.axes[i]}
                    onChange={(e) => changeAxis(i, Number(e.target.value))}
                  />
                </Field>
              ))}
              <Field label="Virtual button A">
                <input
                  type="checkbox"
                  checked={virtual.buttons.includes(0)}
                  onChange={(e) => changeButton(e.target.checked)}
                />
              </Field>
            </div>
          )}
          {error && <ErrorState error={error} />}
          <div className="flex gap-2 flex-wrap">
            <button
              type="button"
              className="btn btn-primary"
              disabled={recording}
              onClick={start}
            >
              <Play size={16} /> Start recording
            </button>
            <button
              type="button"
              className="btn"
              disabled={!recording}
              onClick={() => stop("operator-stop")}
            >
              <Square size={16} /> Stop recording
            </button>
          </div>
          <p className="text-xs text-muted">
            Maximum 60 seconds and 1,200 samples. Recording stops when focus or
            controller connection is lost.
          </p>
        </section>
        <section className="panel p-5 grid gap-4 content-start">
          <div className="flex items-center justify-between gap-2">
            <h2 className="font-semibold">
              {recording ? "Recording" : "Recorded input"}
            </h2>
            <button
              type="button"
              className="btn"
              disabled={recording || !trace?.samples.length}
              onClick={download}
            >
              <Download size={16} /> Download trace
            </button>
          </div>
          <div className="flex items-center gap-2 flex-wrap">
            <span>{count} samples ·</span>
            <p role="status" aria-label="Recording status">
              {recording ? "Recording" : message || "Not recording"}
            </p>
          </div>
          {trace && trace.samples.length > 0 && (
            <Field label="Replay sample">
              <input
                type="range"
                min={0}
                max={trace.samples.length - 1}
                step={1}
                value={position}
                onChange={(e) => setPosition(Number(e.target.value))}
              />
            </Field>
          )}
          {trace && trace.samples[position] && (
            <p className="text-xs text-muted">
              Offset: {trace.samples[position].offsetMs} ms
            </p>
          )}
          {names.map((name, i) => (
            <div key={name} className="grid gap-1">
              <div className="flex justify-between text-sm">
                <span>{name}</span>
                <output aria-live="off" aria-label={name + " recorded value"}>
                  {shown.axes[i].toFixed(2)}
                </output>
              </div>
              <meter
                min={-1}
                max={1}
                value={shown.axes[i]}
                className="w-full"
              />
            </div>
          ))}
          <p className="text-sm">
            Pressed buttons:{" "}
            <output aria-live="off" aria-label="Pressed buttons">
              {shown.buttons.join(", ") || "None"}
            </output>
          </p>
          {trace && (
            <p className="text-xs text-muted">
              Source: {trace.source}; provenance: {trace.provenance}. This trace
              is not a Simvora result or hardware-validation record.
            </p>
          )}
        </section>
      </div>
    </>
  );
}
