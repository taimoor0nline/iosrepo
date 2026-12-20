import { test } from "node:test";
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import {
  ssoConfig,
  beginSso,
  verifyCallback,
  boundedJson,
} from "../lib/federated.ts";
import { permitted } from "../lib/gateway.ts";
const env = {
  AXONFORGE_SSO_ENABLED: "true",
  AXONFORGE_WEB_ORIGIN: "https://app.example.invalid",
  AXONFORGE_SSO_AUTHORIZE_URL: "https://id.example.invalid/authorize",
  AXONFORGE_SSO_TOKEN_URL: "https://id.example.invalid/token",
  AXONFORGE_SSO_CLIENT_ID: "axonforge-browser",
  AXONFORGE_SSO_SCOPE: "axonforge.session",
};
test("browser federation is opt-in, origin pinned, and rejects misconfigured providers", () => {
  assert.equal(ssoConfig({}), null);
  assert.equal(
    ssoConfig({
      ...env,
      AXONFORGE_SSO_TOKEN_URL: "http://id.example.invalid/token",
    }),
    null,
  );
  assert.equal(
    ssoConfig({
      ...env,
      AXONFORGE_SSO_TOKEN_URL: "https://other.example.invalid/token",
    }),
    null,
  );
  assert.equal(
    ssoConfig({
      ...env,
      AXONFORGE_WEB_ORIGIN: "https://app.example.invalid/other",
    }),
    null,
  );
  assert.equal(
    ssoConfig(env).callback,
    "https://app.example.invalid/api/sso/callback",
  );
  assert.equal(permitted("POST", "identity/federated-exchange"), false);
  assert.equal(permitted("POST", "workspace/usage-delivery"), true);
  assert.equal(permitted("PUT", "workspace/usage-delivery"), false);
});
test("authorization flow binds state and S256 proof and rejects duplicate, invalid and mismatched callbacks", () => {
  const flow = beginSso(ssoConfig(env));
  const query = new URL(flow.url).searchParams;
  const [state, verifier] = flow.cookie.split(".");
  assert.equal(query.get("state"), state);
  assert.equal(
    query.get("code_challenge"),
    createHash("sha256").update(verifier).digest("base64url"),
  );
  assert.equal(query.get("code_challenge_method"), "S256");
  const cb = new URLSearchParams({ state, code: "fixture-code" });
  assert.deepEqual(verifyCallback(flow.cookie, cb), {
    code: "fixture-code",
    verifier,
  });
  assert.equal(verifyCallback(undefined, cb), null);
  assert.equal(verifyCallback(beginSso(ssoConfig(env)).cookie, cb), null);
  cb.append("code", "extra");
  assert.equal(verifyCallback(flow.cookie, cb), null);
});
test("provider response is bounded and failure never yields identity", async () => {
  assert.deepEqual(await boundedJson(new Response('{"ok":true}')), {
    ok: true,
  });
  await assert.rejects(boundedJson(new Response("x".repeat(100)), 16));
  await assert.rejects(boundedJson(new Response("{}", { status: 503 })));
});
