import { createHash, randomBytes, timingSafeEqual } from "node:crypto";

type Env = Record<string, string | undefined>;
export type SsoConfig = {
  origin: string;
  authorize: string;
  token: string;
  clientId: string;
  scope: string;
  callback: string;
  secure: boolean;
};
const callbackPath = "/api/sso/callback";
export function ssoConfig(env: Env = process.env): SsoConfig | null {
  if (env.AXONFORGE_SSO_ENABLED !== "true") return null;
  try {
    const origin = new URL(env.AXONFORGE_WEB_ORIGIN || "");
    const allowLocal =
      env.AXONFORGE_SSO_LOOPBACK_FIXTURE === "true" &&
      env.AXONFORGE_INSECURE_LOCAL_COOKIE === "true" &&
      origin.protocol === "http:" &&
      ["127.0.0.1", "localhost"].includes(origin.hostname);
    function endpoint(raw: string | undefined) {
      const u = new URL(raw || "");
      if (
        !(
          u.protocol === "https:" ||
          (allowLocal &&
            u.protocol === "http:" &&
            ["127.0.0.1", "localhost"].includes(u.hostname))
        ) ||
        u.username ||
        u.password ||
        u.search ||
        u.hash
      )
        throw Error("Untrusted federation endpoint");
      return u;
    }
    endpoint(origin.href);
    if (origin.pathname !== "/") return null;
    const authorize = endpoint(env.AXONFORGE_SSO_AUTHORIZE_URL);
    const token = endpoint(env.AXONFORGE_SSO_TOKEN_URL);
    const clientId = env.AXONFORGE_SSO_CLIENT_ID || "";
    const scope = env.AXONFORGE_SSO_SCOPE || "";
    if (
      !/^[\x21-\x7e]{1,256}$/.test(clientId) ||
      !/^[\x21-\x7e]+(?: [\x21-\x7e]+)*$/.test(scope) ||
      scope.length > 256 ||
      authorize.origin !== token.origin
    )
      return null;
    return {
      origin: origin.origin,
      authorize: authorize.href,
      token: token.href,
      clientId,
      scope,
      callback: origin.origin + callbackPath,
      secure: origin.protocol === "https:",
    };
  } catch {
    return null;
  }
}
export function beginSso(config: SsoConfig) {
  const state = randomBytes(32).toString("base64url");
  const verifier = randomBytes(32).toString("base64url");
  const challenge = createHash("sha256").update(verifier).digest("base64url");
  const target = new URL(config.authorize);
  target.search = new URLSearchParams({
    response_type: "code",
    client_id: config.clientId,
    redirect_uri: config.callback,
    scope: config.scope,
    state,
    code_challenge: challenge,
    code_challenge_method: "S256",
  }).toString();
  return { url: target.href, cookie: state + "." + verifier };
}
export function verifyCallback(
  cookie: string | undefined,
  query: URLSearchParams,
) {
  const [state, verifier, ...extra] = (cookie || "").split(".");
  const offered = query.get("state") || "";
  const code = query.get("code") || "";
  const valid = /^[A-Za-z0-9_-]{43}$/;
  if (
    extra.length ||
    !valid.test(state) ||
    !valid.test(verifier || "") ||
    !valid.test(offered) ||
    query.getAll("state").length !== 1 ||
    query.getAll("code").length !== 1 ||
    query.has("error") ||
    !/^[\x21-\x7e]{1,2048}$/.test(code) ||
    !timingSafeEqual(Buffer.from(state), Buffer.from(offered))
  )
    return null;
  return { code, verifier };
}
export async function boundedJson(
  response: Response,
  limit = 32768,
): Promise<unknown> {
  if (!response.ok || !response.body) throw Error("Provider rejected request");
  const reader = response.body.getReader();
  const chunks: Uint8Array[] = [];
  let total = 0;
  try {
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      total += value.byteLength;
      if (total > limit) {
        await reader.cancel();
        throw Error("Oversized response");
      }
      chunks.push(value);
    }
    return JSON.parse(Buffer.concat(chunks).toString("utf8"));
  } finally {
    reader.releaseLock();
  }
}
