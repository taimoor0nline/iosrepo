export const actions = {
  register: ["Register pilot", "تسجيل المشروع التجريبي"],
  deploy: ["Record deployment", "تسجيل النشر"],
  support: ["Open support case", "فتح طلب دعم"],
  resolve: ["Record resolution", "تسجيل الحل"],
  submit: ["Submit for review", "إرسال للمراجعة"],
  return: ["Return for changes", "إعادة للتعديل"],
  approve: ["Approve documentation", "اعتماد الوثائق"],
  reopen: ["Reopen documentation", "إعادة فتح الوثائق"],
};

export const states = {
  unregistered: ["Unregistered", "غير مسجّل"],
  onboarding: ["Onboarding", "قيد الإعداد"],
  deployed: ["Deployment recorded", "تم تسجيل النشر"],
  support: ["Support case open", "طلب الدعم مفتوح"],
  submitted: ["Awaiting independent review", "بانتظار مراجعة مستقلة"],
  returned: ["Returned for changes", "أُعيد للتعديل"],
  documented: ["Documentation approved", "تم اعتماد الوثائق"],
};

export type Action = keyof typeof actions;
type State = keyof typeof states;
export type Workflow = {
  projectId: string;
  projectVersion: string;
  profileRevision: string;
  version: string | null;
  state: State;
  customerReference: string | null;
  supportReference: string | null;
  allowedActions: Action[];
  blockers: string[];
  physicalAcceptance: "not-established-by-workflow";
  history: {
    action: Action;
    state: State;
    reference: string;
    actorId: string;
    occurredAt: string;
    version: string;
  }[];
};

const blockers: Record<string, string[]> = {
  "asset-inactive": [
    "The project asset is archived",
    "أصل المشروع مؤرشف",
  ],
  "project-review": ["Project review required", "يلزم مراجعة المشروع"],
  "profile-approval": [
    "Current approved equipment profile required",
    "يلزم ملف معدات معتمد وساري المفعول",
  ],
  "case:bench": [
    "Bench test evidence incomplete",
    "أدلة اختبار المنصة غير مكتملة",
  ],
  "case:hil": [
    "Hardware-in-the-loop test evidence incomplete",
    "أدلة اختبار الأجهزة ضمن الحلقة غير مكتملة",
  ],
  "case:site": [
    "Site test evidence incomplete",
    "أدلة اختبار الموقع غير مكتملة",
  ],
  "adverse-evidence": [
    "Unresolved failed or blocked results",
    "نتائج فاشلة أو متوقفة لم تتم معالجتها",
  ],
  "unverified-evidence": [
    "Evidence verification required",
    "يلزم التحقق من الأدلة",
  ],
  "evidence-changed": [
    "Evidence changed since submission",
    "تغيّرت الأدلة بعد الإرسال",
  ],
};

const checklist: Record<string, string> = {
  inspection: "الفحص",
  installation: "التركيب",
  commissioning: "التشغيل التجريبي",
  "risk-review": "مراجعة المخاطر",
  "owner-authorization": "تفويض المالك",
  "oem-interface-review": "مراجعة واجهة الشركة المصنّعة",
  "hazard-assessment": "تقييم الأخطار",
  "isolation-plan": "خطة العزل",
  "protective-function-review": "مراجعة وظائف الحماية",
  "operator-qualification": "تأهيل المشغّل",
  "site-security-review": "مراجعة أمن الموقع",
  "mobile-platform-review": "مراجعة المنصة المتحركة",
  "hydraulic-isolation-review": "مراجعة العزل الهيدروليكي",
  "field-communications-review": "مراجعة الاتصالات الميدانية",
  "operational-envelope-review": "مراجعة حدود التشغيل",
  "process-interface-review": "مراجعة واجهة العملية",
  "customer-handover-review": "مراجعة التسليم للعميل",
  "hazardous-area-review": "مراجعة المناطق الخطرة",
};

export function blockerLabel(code: string, ar: boolean) {
  if (code.startsWith("checklist:")) {
    const key = code.slice("checklist:".length);
    return ar
      ? "يلزم اجتياز مراجعة قائمة التحقق من " + (checklist[key] ?? key)
      : "Reviewed checklist pass required for " + key.replaceAll("-", " ");
  }
  return blockers[code]?.[ar ? 1 : 0] ?? code;
}

export function statusLabel(
  workflow: Pick<Workflow, "state" | "blockers">,
  ar: boolean,
) {
  if (workflow.state === "documented" && workflow.blockers.length > 0)
    return ar
      ? "يلزم مراجعة الاعتماد السابق"
      : "Previous approval needs review";
  return states[workflow.state][ar ? 1 : 0];
}
