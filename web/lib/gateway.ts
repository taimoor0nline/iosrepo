const id =
  "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
const catalog =
  "(teams|team-members|customers|sites|locations|partners|partner-accounts|partner-sites|core-bindings)";
const namedCatalog = "(teams|customers|sites|locations|partners)";
const engineering =
  "(project|component|bom|checklist|robot-model|firmware|validation|handover|test-case)";
const routes: [string, RegExp][] = [
  ["GET", new RegExp("^edge-releases(/" + id + "|/gateway/" + id + ")?$")],
  ["POST", /^edge-releases$/],
  ["GET", /^workspace\/(provider-recovery|health-summary)$/],
  ["GET", /^workspace\/operational-alerts$/],
  ["PUT", /^workspace\/operational-alerts$/],
  ["POST", /^workspace\/audit-export$/],
  ["GET", new RegExp("^vision-releases(/" + id + "(/selection)?)?$")],
  ["POST", new RegExp("^vision-releases(/" + id + "/transition)?$")],
  ["PUT", new RegExp("^vision-releases/" + id + "$")],
  ["GET", /^platform\/(access|workspaces)$/],
  ["POST", /^platform\/organizations$/],
  ["POST", new RegExp("^platform/organizations/" + id + "/catalog-export$")],
  ["POST", new RegExp("^platform/organizations/" + id + "/workspaces$")],
  ["PUT", new RegExp("^platform/organizations/" + id + "$")],
  ["GET", /^identity\/workspaces$/],
  ["POST", /^identity\/workspaces\/(link|switch)$/],
  ["DELETE", new RegExp("^identity/workspaces/" + id + "$")],
  ["GET", /^identity\/invitations(\/options)?$/],
  ["POST", /^identity\/invitations(\/accept)?$/],
  ["POST", new RegExp("^identity/invitations/" + id + "/revoke$")],
  ["GET", /^workspace\/site-assets$/],
  ["PUT", new RegExp("^workspace/partner-sites/" + id + "$")],
  [
    "GET",
    new RegExp(
      "^engineering/(validation|firmware)/" + id + "/artifact(/download)?$",
    ),
  ],
  ["POST", /^engineering\/validation\/import-result$/],
  ["POST", new RegExp("^engineering/validation/" + id + "/link-test-case$")],
  [
    "POST",
    new RegExp("^engineering/(validation|firmware)/" + id + "/artifact$"),
  ],
  [
    "POST",
    new RegExp("^engineering/project/" + id + "/(reuse-bom|reuse-checklist)$"),
  ],
  [
    "GET",
    new RegExp(
      "^engineering/project/" +
        id +
        "/(pilot-evidence|pilot-workflow|handover-package)$",
    ),
  ],
  [
    "POST",
    new RegExp(
      "^engineering/project/" + id + "/(run-rehearsal|pilot-workflow)$",
    ),
  ],
  [
    "POST",
    new RegExp("^engineering/robot-model/" + id + "/record-calibration$"),
  ],
  ["GET", /^integrations\/external-references$/],
  ["GET", new RegExp("^integrations/handoff/assets/" + id + "(/capture)?$")],
  [
    "POST",
    new RegExp("^integrations/external-references(/" + id + "/retire)?$"),
  ],
  ["PUT", new RegExp("^integrations/external-references/" + id + "$")],
  ["GET", new RegExp("^robot-models/" + id + "/structure$")],
  ["POST", new RegExp("^robot-models/" + id + "/structure$")],
  ["GET", /^fleet$/],
  [
    "GET",
    new RegExp("^telemetry-retention(/status|/capacity|/" + id + "/preview)?$"),
  ],
  ["POST", new RegExp("^telemetry-retention(/" + id + "/purge)?$")],
  ["PUT", new RegExp("^telemetry-retention/" + id + "(/schedule)?$")],
  ["GET", /^advisories\/(rules|events|approved-channels)$/],
  [
    "POST",
    new RegExp(
      "^advisories/(rules(/" +
        id +
        "/retire)?|events/" +
        id +
        "/(acknowledge|notify-self))$",
    ),
  ],
  ["GET", new RegExp("^engineering/" + engineering + "(/" + id + ")?$")],
  [
    "POST",
    new RegExp(
      "^engineering/" + engineering + "(/" + id + "/(review|retire))?$",
    ),
  ],
  ["PUT", new RegExp("^engineering/" + engineering + "/" + id + "$")],
  ["GET", new RegExp("^equipment-profiles(/" + id + ")?$")],
  ["GET", new RegExp("^equipment-profiles/" + id + "/oem(/export)?$")],
  ["POST", new RegExp("^equipment-profiles/" + id + "/oem$")],
  [
    "POST",
    new RegExp("^equipment-profiles(/" + id + "/(approve|retire|reuse))?$"),
  ],
  ["PUT", new RegExp("^equipment-profiles/" + id + "$")],
  ["GET", /^observations(\/(recording|export|trend))?$/],
  ["GET", /^integrations\/simvora\/(capabilities|catalog)$/],
  ["POST", /^integrations\/simvora\/launches$/],
  ["POST", /^integrations\/simvora\/results\/import$/],
  ["GET", new RegExp("^channels(/" + id + ")?$")],
  ["POST", new RegExp("^channels(/" + id + "/(approve|retire|reuse))?$")],
  ["GET", new RegExp("^edge-management(/(settings|" + id + "))?$")],
  ["POST", new RegExp("^edge-management(/" + id + "/(enrollment|revoke))?$")],
  ["PUT", new RegExp("^edge-management/" + id + "$")],
  [
    "GET",
    new RegExp(
      "^workspace/(commercial-status|commercial-directory|usage-delivery|usage-reconciliation|capture-usage|context|" +
        catalog +
        "(/" +
        id +
        ")?)$",
    ),
  ],
  ["POST", /^workspace\/usage-delivery$/],
  ["POST", new RegExp("^workspace/" + catalog + "$")],
  ["PUT", new RegExp("^workspace/(context|" + namedCatalog + "/" + id + ")$")],
  ["DELETE", new RegExp("^workspace/" + catalog + "/" + id + "$")],
  [
    "GET",
    new RegExp(
      "^identity/(me|profile|permissions|role-templates|sessions|actors|actor-names|users|roles|services)(/" +
        id +
        ")?$",
    ),
  ],
  [
    "POST",
    new RegExp(
      "^identity/(login|logout|password/(change|reset|recovery-request)|users|roles|services|users/" +
        id +
        "/(recovery|unlock)|services/" +
        id +
        "/rotate)$",
    ),
  ],
  ["PUT", new RegExp("^identity/(me|users/" + id + "|roles/" + id + ")$")],
  [
    "DELETE",
    new RegExp(
      "^identity/(users|roles|services|sessions)/" +
        id +
        "$|^identity/users/" +
        id +
        "/sessions$",
    ),
  ],
  ["GET", new RegExp("^assets(/" + id + ")?$")],
  ["POST", new RegExp("^assets(/" + id + "/archive)?$")],
  ["PUT", new RegExp("^assets/" + id + "(/location)?$")],
  [
    "GET",
    new RegExp(
      "^email/(settings|deliveries(/" + id + ")?|recipients/" + id + ")$",
    ),
  ],
  ["PUT", new RegExp("^email/recipients/" + id + "$")],
  ["POST", new RegExp("^email/(test|recovery/" + id + ")$")],
];
export function permitted(method: string, path: string) {
  return routes.some(([m, p]) => m === method && p.test(path));
}
export function safeOrigin(
  method: string,
  origin: string | null,
  expected: string,
) {
  return method === "GET" || (origin !== null && origin === expected);
}

export function requestLimit(method: string, path: string) {
  if (
    method === "POST" &&
    new RegExp("^equipment-profiles/" + id + "/oem$").test(path)
  )
    return 256 * 1024;
  return method === "POST" &&
    new RegExp("^engineering/(validation|firmware)/" + id + "/artifact$").test(
      path,
    )
    ? 1536 * 1024
    : 32768;
}

// Count decoded bytes, even when the upstream uses compression or no length header.
export async function gatewayBody(response: Response, limit: number) {
  if (!response.body) return "";
  const reader = response.body.getReader();
  const decoder = new TextDecoder("utf-8", { fatal: true });
  const parts: string[] = [];
  try {
    const length = Number(response.headers.get("content-length") ?? "0");
    if (!Number.isSafeInteger(length) || length < 0 || length > limit)
      throw Error("Invalid response size");
    let received = 0;
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      received += value.byteLength;
      if (received > limit) throw Error("Response too large");
      parts.push(decoder.decode(value, { stream: true }));
    }
    if (!received) return "";
    const type = response.headers
      .get("content-type")
      ?.split(";")[0]
      .trim()
      .toLowerCase();
    if (type !== "application/json" && type !== "application/problem+json")
      throw Error("Unexpected response type");
    parts.push(decoder.decode());
    const raw = parts.join("");
    JSON.parse(raw); // Keep the original numeric and timestamp representation for exports.
    return raw;
  } catch (error) {
    await reader.cancel().catch(() => {});
    throw error;
  } finally {
    reader.releaseLock();
  }
}

export function sessionFromBody(raw: string) {
  const session = JSON.parse(raw);
  if (
    typeof session?.token !== "string" ||
    !/^[0-9a-f]{64}$/.test(session.token) ||
    typeof session.expiresAt !== "string"
  )
    throw Error("Invalid session response");
  const expires = new Date(session.expiresAt);
  if (!Number.isFinite(expires.valueOf()) || expires <= new Date())
    throw Error("Invalid session expiration");
  return { token: session.token as string, expires };
}
