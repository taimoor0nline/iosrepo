"use client";
import { useEffect, useState } from "react";
import { api, ApiError } from "../lib/api";
import {
  actions,
  blockerLabel,
  states,
  statusLabel,
  type Action,
  type Workflow,
} from "../lib/pilot";
import { timestamp } from "./DataTable";
import { MutationForm } from "./Forms";
import { Details, ErrorState, Field } from "./Ui";

type References = {
  customerReference: string;
  supportReference: string;
  reference: string;
};
const fields = {
  customerReference: ["Customer reference", "مرجع العميل"],
  supportReference: ["Support reference", "مرجع الدعم"],
  reference: ["Record reference", "مرجع السجل"],
};
const safety = [
  "These records document the pilot. They do not operate equipment or establish physical acceptance.",
  "توثّق هذه السجلات المشروع التجريبي فقط. ولا تشغّل المعدات أو تثبت القبول الميداني.",
];

function TransitionForm({
  workflow,
  action,
  ar,
  close,
  saved,
}: {
  workflow: Workflow;
  action: Action;
  ar: boolean;
  close: () => void;
  saved: () => void;
}) {
  const [form, setForm] = useState<References>({
    customerReference: "",
    supportReference: "",
    reference: "",
  });
  const lang = ar ? 1 : 0;
  const inputs: (keyof References)[] =
    action === "register"
      ? ["customerReference", "supportReference", "reference"]
      : ["reference"];
  async function save() {
    try {
      await api(
        "engineering/project/" + workflow.projectId + "/pilot-workflow",
        "POST",
        {
          projectVersion: workflow.projectVersion,
          version: workflow.version,
          action,
          ...Object.fromEntries(inputs.map((key) => [key, form[key].trim()])),
        },
      );
      saved();
    } catch (e) {
      if (e instanceof ApiError && e.status === 409)
        throw Error(
          ar
            ? "تغيّر السجل أو لم يعد الإجراء متاحًا. أغلق النافذة وحدّث البيانات."
            : "The record changed or the action is unavailable. Close the dialog and refresh.",
        );
      if (ar)
        throw Error("تعذّر حفظ السجل. راجع المراجع والصلاحيات وحاول مجددًا.");
      throw e;
    }
  }
  return (
    <MutationForm
      title={actions[action][lang]}
      label={actions[action][lang]}
      close={close}
      save={save}
      locale={ar ? "ar" : "en"}
    >
      <p className="text-sm">{safety[lang]}</p>
      {inputs.map((key) => (
        <Field key={key} label={fields[key][lang] + " *"}>
          <input
            required
            dir="auto"
            pattern=".*\S.*"
            maxLength={120}
            value={form[key]}
            onChange={(event) =>
              setForm({ ...form, [key]: event.target.value })
            }
          />
        </Field>
      ))}
    </MutationForm>
  );
}

function PilotActivity({
  history,
  ar,
}: {
  history: Workflow["history"];
  ar: boolean;
}) {
  const [names, setNames] = useState<Record<string, string>>({});
  const lang = ar ? 1 : 0;
  useEffect(() => {
    const abort = new AbortController();
    const ids = [...new Set(history.map((item) => item.actorId))];
    api<{ id: string; displayName: string }[]>(
      "identity/actor-names?" +
        new URLSearchParams(ids.map((id) => ["id", id])),
      "GET",
      undefined,
      abort.signal,
    )
      .then((items) =>
        setNames(Object.fromEntries(items.map((x) => [x.id, x.displayName]))),
      )
      .catch(() => {});
    return () => abort.abort();
  }, [history]);
  return (
    <details>
      <summary className="cursor-pointer font-medium">
        {ar ? "أحدث أنشطة المشروع التجريبي" : "Recent pilot activity"}
      </summary>
      <ol className="max-h-72 overflow-auto">
        {history.map((event) => (
          <li className="border-b border-line py-2" key={event.version}>
            <p>
              {actions[event.action][lang]} · <bdi>{event.reference}</bdi> ·{" "}
              {states[event.state][lang]}
            </p>
            <p className="text-muted">
              <bdi>{names[event.actorId] ?? event.actorId}</bdi> ·{" "}
              <time dateTime={event.occurredAt}>
                {timestamp(event.occurredAt)}
              </time>
            </p>
          </li>
        ))}
      </ol>
    </details>
  );
}

export default function PilotWorkflow({
  id,
  manage,
  refreshReport,
}: {
  id: string;
  manage: boolean;
  refreshReport: () => void;
}) {
  const [workflow, setWorkflow] = useState<Workflow | null>(null),
    [error, setError] = useState(""),
    [revision, setRevision] = useState(0),
    [action, setAction] = useState<Action | null>(null),
    [ar, setAr] = useState(false);
  const lang = ar ? 1 : 0;
  function refresh() {
    setAction(null);
    setWorkflow(null);
    setError("");
    setRevision((value) => value + 1);
    refreshReport();
  }
  useEffect(() => {
    const abort = new AbortController();
    api<Workflow>(
      "engineering/project/" + id + "/pilot-workflow",
      "GET",
      undefined,
      abort.signal,
    )
      .then((value) => {
        if (
          value.projectId !== id ||
          !Object.hasOwn(states, value.state) ||
          !value.allowedActions.every((item) => Object.hasOwn(actions, item)) ||
          !value.history.every(
            (entry) =>
              Object.hasOwn(actions, entry.action) &&
              Object.hasOwn(states, entry.state),
          ) ||
          value.physicalAcceptance !== "not-established-by-workflow"
        )
          throw Error("Invalid pilot record.");
        if (!abort.signal.aborted) setWorkflow(value);
      })
      .catch((e) => {
        if (!abort.signal.aborted) setError(e.message);
      });
    return () => abort.abort();
  }, [id, revision]);
  return (
    <section
      className="grid min-w-0 gap-3 border-b border-line pb-4 [overflow-wrap:anywhere]"
      lang={ar ? "ar" : "en"}
      dir={ar ? "rtl" : "ltr"}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold">
          {ar ? "توثيق المشروع التجريبي" : "Pilot documentation"}
        </h2>
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            className="btn"
            lang={ar ? "en" : "ar"}
            onClick={() => setAr(!ar)}
          >
            {ar ? "English" : "العربية"}
          </button>
          <button
            type="button"
            className="btn"
            onClick={refresh}
            disabled={!error && !workflow}
          >
            {ar ? "تحديث" : "Refresh"}
          </button>
        </div>
      </div>
      <p className="text-sm">{safety[lang]}</p>
      {error ? (
        <ErrorState
          error={ar ? "تعذّر تحميل السجل. حدّث البيانات للمحاولة مجددًا." : error}
        />
      ) : !workflow ? (
        <p role="status">{ar ? "جارٍ التحميل…" : "Loading pilot…"}</p>
      ) : (
        <>
          <Details
            values={[
              [
                ar ? "الحالة" : "Pilot status",
                <span key="status" role="status">
                  {statusLabel(workflow, ar)}
                </span>,
              ],
              [
                fields.customerReference[lang],
                <bdi key="customer">{workflow.customerReference ?? "—"}</bdi>,
              ],
              [
                fields.supportReference[lang],
                <bdi key="support">{workflow.supportReference ?? "—"}</bdi>,
              ],
            ]}
          />
          {manage && workflow.allowedActions.length > 0 && (
            <div className="flex flex-wrap gap-2">
              {workflow.allowedActions.map((item) => (
                <button
                  type="button"
                  key={item}
                  className="btn"
                  onClick={() => setAction(item)}
                >
                  {actions[item][lang]}
                </button>
              ))}
              {action && (
                <TransitionForm
                  action={action}
                  workflow={workflow}
                  ar={ar}
                  close={() => setAction(null)}
                  saved={refresh}
                />
              )}
            </div>
          )}
          {workflow.blockers.length > 0 && (
            <div>
              <h3 className="font-medium">
                {ar
                  ? "عوائق اعتماد وثائق التشغيل التجريبي"
                  : "Commissioning documentation blockers"}
              </h3>
              <ul className="list-disc ps-5 sm:columns-2">
                {workflow.blockers.map((code) => (
                  <li key={code} className="break-inside-avoid">
                    {blockerLabel(code, ar)}
                  </li>
                ))}
              </ul>
            </div>
          )}
          {workflow.history.length > 0 && (
            <PilotActivity history={workflow.history} ar={ar} />
          )}
        </>
      )}
    </section>
  );
}
