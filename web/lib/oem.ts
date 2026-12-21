export const fieldTypes = ["text", "number", "boolean", "json"] as const;
export type OemField = {
  key: string;
  label: string;
  type: (typeof fieldTypes)[number];
  value: string;
  unit?: string | null;
};
export type OemSignal = {
  key: string;
  label: string;
  protocol: string;
  sourceRef: string;
  unit: string;
  settings: string;
};
export type OemData = { parameters: OemField[]; signals: OemSignal[] };
export type OemRevision = OemData & {
  id: string;
  revision: number;
  state: string;
  reference: string;
  createdAt: string;
  createdBy: string;
  updatedBy: string;
  updatedAt: string;
  closureReference: string | null;
  approvedAt: string | null;
  approvedBy: string | null;
  approvalReference: string | null;
};
export type OemDecision = "approve" | "retire" | "discard";
export type OemRegistry = {
  profileId: string;
  profileRevision: string | null;
  manufacturer: string | null;
  model: string | null;
  version: string | null;
  canExport: boolean;
  active: OemRevision | null;
  draft: OemRevision | null;
  history: OemRevision[];
  allowedActions: ("save" | OemDecision)[];
};
const credential =
  /^(password|secret|token|accesstoken|refreshtoken|apikey|privatekey|credentials?|connectionstring|authorization)$/i;
const identifier = /^[A-Za-z][A-Za-z0-9_.-]*$/;
const reserved = (key: string) =>
  credential.test(key.replace(/[^a-zA-Z0-9]/g, ""));
function checkJson(value: string, location: string, object = false) {
  let parsed: unknown;
  try {
    parsed = JSON.parse(value);
  } catch {
    throw Error(location + " requires valid JSON.");
  }
  if (
    object &&
    (!parsed || typeof parsed !== "object" || Array.isArray(parsed))
  )
    throw Error(location + " requires a JSON object.");
  function check(v: unknown, depth: number) {
    if (!v || typeof v !== "object") return;
    if (depth > 8) throw Error(location + " exceeds eight levels of JSON.");
    for (const [k, item] of Object.entries(v)) {
      if (reserved(k)) throw Error(location + " contains a credential field.");
      check(item, depth + 1);
    }
  }
  check(parsed, 1);
}

export function validateOem(data: OemData) {
  const { parameters, signals } = data;
  if (
    !Array.isArray(parameters) ||
    !Array.isArray(signals) ||
    parameters.length > 128 ||
    signals.length > 128
  )
    throw Error("Supply up to 128 parameters and 128 signals.");
  if (!parameters.length && !signals.length)
    throw Error("Add a parameter or a signal.");
  const keys = new Set<string>();
  function common(
    entry: OemField | OemSignal,
    location: string,
    fields: string[],
  ) {
    if (
      !entry ||
      typeof entry !== "object" ||
      Object.keys(entry).some((k) => !fields.includes(k))
    )
      throw Error(location + " has unsupported fields.");
    if (
      typeof entry.key !== "string" ||
      entry.key.length > 64 ||
      !identifier.test(entry.key)
    )
      throw Error(
        location +
          " needs a key starting with a letter. Use letters, numbers, dots, underscores or hyphens.",
      );
    if (reserved(entry.key)) throw Error(location + " uses a credential key.");
    if (keys.has(entry.key.toLowerCase()))
      throw Error(
        location + " needs a unique key across parameters and signals.",
      );
    keys.add(entry.key.toLowerCase());
    if (
      typeof entry.label !== "string" ||
      !entry.label.trim() ||
      entry.label.length > 120
    )
      throw Error(location + " needs a label of up to 120 characters.");
    if (
      entry.unit != null &&
      (typeof entry.unit !== "string" || entry.unit.length > 32)
    )
      throw Error(location + " needs a unit of up to 32 characters.");
  }
  parameters.forEach((p, i) => {
    const at = "Parameter " + (i + 1);
    common(p, at, ["key", "label", "type", "unit", "value"]);
    if (
      !fieldTypes.includes(p.type) ||
      typeof p.value !== "string" ||
      !p.value.trim() ||
      p.value.includes("\0") ||
      p.value.length > 4096
    )
      throw Error(
        at + " needs a supported type and a value of up to 4,096 characters.",
      );
    if (p.type === "boolean" && !["true", "false"].includes(p.value))
      throw Error(at + " requires true or false.");
    if (
      p.type === "number" &&
      !/^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?$/.test(p.value.trim())
    )
      throw Error(at + " requires a decimal number.");
    if (p.type === "json") checkJson(p.value, at);
  });
  const sources = new Set<string>();
  signals.forEach((s, i) => {
    const at = "Signal " + (i + 1);
    common(s, at, [
      "key",
      "label",
      "protocol",
      "sourceRef",
      "unit",
      "settings",
    ]);
    if (
      typeof s.protocol !== "string" ||
      s.protocol.length > 40 ||
      !identifier.test(s.protocol)
    )
      throw Error(at + " requires a protocol identifier.");
    if (
      typeof s.sourceRef !== "string" ||
      !s.sourceRef.trim() ||
      s.sourceRef.length > 120 ||
      !s.unit?.trim()
    )
      throw Error(at + " needs a source reference and unit.");
    if (typeof s.settings !== "string" || s.settings.length > 4096)
      throw Error(at + " needs settings of up to 4,096 characters.");
    const source = s.protocol.toLowerCase() + ":" + s.sourceRef.trim();
    if (sources.has(source))
      throw Error(at + " repeats an existing protocol and source reference.");
    sources.add(source);
    checkJson(s.settings, at + " settings", true);
  });
  if (
    new TextEncoder().encode(JSON.stringify({ parameters, signals })).length >
    65536
  )
    throw Error("Parameters and signals must fit in 64 KiB.");
}

// Keep numbers and nested JSON as their original strings. No approval, version
// or scope fields from a file can become part of the destination draft.
export function readOemFile(text: string): OemData {
  let source;
  try {
    source = JSON.parse(text);
  } catch {
    throw Error("Choose a valid OEM JSON file.");
  }
  if (
    !source ||
    typeof source !== "object" ||
    Array.isArray(source) ||
    (Object.keys(source).some((k) => k !== "parameters" && k !== "signals") &&
      (source.schemaVersion !== 1 ||
        source.kind !== "oem-documentation" ||
        source.readOnly !== true))
  )
    throw Error(
      "Use an OEM documentation export or a parameters and signals file.",
    );
  const data = { parameters: source.parameters, signals: source.signals };
  validateOem(data);
  return data;
}
