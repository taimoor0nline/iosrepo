// Real Next.js production server, cross-site OAuth redirects, BFF cookie and a
// contract fixture for the token provider and API. The .NET suite independently
// exercises the real introspection and one-time local session exchange.
import assert from "node:assert/strict";
import http from "node:http";
import { createHash } from "node:crypto";
import { spawn } from "node:child_process";
import { resolve } from "node:path";
import { chromium } from "@playwright/test";
const origin = "http://127.0.0.1:3211";
const access = "fixture-provider-access-token";
const session = "fixture-axonforge-local-session";
let challenge,
  exchangeCount = 0,
  verified = false;
const server = http.createServer(async (req, res) => {
  const u = new URL(req.url, "http://localhost");
  function send(status, data) {
    res.writeHead(status, { "Content-Type": "application/json" });
    res.end(JSON.stringify(data));
  }
  try {
    if (u.pathname === "/authorize") {
      assert.equal(
        u.searchParams.get("redirect_uri"),
        origin + "/api/sso/callback",
      );
      assert.equal(u.searchParams.get("code_challenge_method"), "S256");
      challenge = u.searchParams.get("code_challenge");
      res.writeHead(303, {
        Location:
          origin +
          "/api/sso/callback?" +
          new URLSearchParams({
            code: "one-use-code",
            state: u.searchParams.get("state"),
          }),
      });
      res.end();
    } else if (u.pathname === "/token") {
      let data = "";
      for await (const c of req) data += c;
      const form = new URLSearchParams(data);
      assert.equal(form.get("code"), "one-use-code");
      assert.equal(form.get("client_id"), "fixture-browser");
      assert.equal(form.get("redirect_uri"), origin + "/api/sso/callback");
      assert.equal(
        createHash("sha256")
          .update(form.get("code_verifier"))
          .digest("base64url"),
        challenge,
      );
      send(200, { access_token: access, token_type: "Bearer" });
    } else if (u.pathname === "/api/v1/identity/federated-exchange") {
      let data = "";
      for await (const c of req) data += c;
      assert.deepEqual(JSON.parse(data), { accessToken: access });
      exchangeCount++;
      send(200, {
        token: session,
        expiresAt: new Date(Date.now() + 240000).toISOString(),
      });
    } else if (u.pathname === "/api/v1/identity/me") {
      if (req.headers.authorization !== "Bearer " + session) {
        send(401, {});
        return;
      }
      verified = true;
      send(200, {
        actorId: "11111111-1111-4111-8111-111111111111",
        displayName: "Fixture user",
        permissions: ["registry.read"],
        isService: false,
        isPartner: false,
        organizationId: "22222222-2222-4222-8222-222222222222",
        workspaceId: "33333333-3333-4333-8333-333333333333",
      });
    } else send(404, {});
  } catch {
    send(400, {});
  }
});
await new Promise((resolve) => server.listen(0, resolve));
const provider = "http://localhost:" + server.address().port;
const standalone = process.env.AXONFORGE_TEST_STANDALONE_DIR;
const app = spawn(
  process.execPath,
  standalone
    ? [resolve(standalone, "server.js")]
    : [
        "node_modules/next/dist/bin/next",
        "start",
        "--hostname",
        "127.0.0.1",
        "--port",
        "3211",
      ],
  {
    cwd: process.cwd(),
    stdio: "inherit",
    env: {
      ...process.env,
      ...(standalone
        ? { NODE_ENV: "production", HOSTNAME: "127.0.0.1", PORT: "3211" }
        : {}),
      AXONFORGE_WEB_ORIGIN: origin,
      AXONFORGE_API_URL: provider,
      AXONFORGE_INSECURE_LOCAL_COOKIE: "true",
      AXONFORGE_SSO_LOOPBACK_FIXTURE: "true",
      AXONFORGE_SSO_ENABLED: "true",
      AXONFORGE_SSO_AUTHORIZE_URL: provider + "/authorize",
      AXONFORGE_SSO_TOKEN_URL: provider + "/token",
      AXONFORGE_SSO_CLIENT_ID: "fixture-browser",
      AXONFORGE_SSO_SCOPE: "axonforge.session",
    },
  },
);
let browser;
try {
  for (let i = 0; i < 45; i++) {
    try {
      if ((await fetch(origin + "/login")).ok) break;
    } catch {}
    await new Promise((r) => setTimeout(r, 1000));
  }
  browser = await chromium.launch({
    headless: true,
    executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE || undefined,
  });
  const page = await browser.newPage();
  await page.goto(origin + "/api/sso/callback?state=bad&code=bad");
  await page
    .getByRole("alert")
    .filter({ hasText: "Federated sign-in was not accepted" })
    .waitFor();
  assert.equal(exchangeCount, 0);
  await page
    .getByRole("button", { name: "Sign in with organization SSO" })
    .click();
  await page.getByRole("link", { name: "Continue to AxonForge" }).waitFor();
  const landing = new URL(page.url());
  assert.equal(landing.pathname, "/login");
  assert.equal(landing.search, "?sso=continue");
  await page.reload();
  await page.getByRole("link", { name: "Continue to AxonForge" }).waitFor();
  assert.equal(exchangeCount, 1);
  assert.ok(!(await page.content()).includes(access));
  assert.ok(!(await page.content()).includes(session));
  const cookies = await page.context().cookies();
  const saved = cookies.find((c) => c.name === "axonforge_session");
  assert.ok(saved?.httpOnly && saved.sameSite === "Strict");
  assert.ok(!cookies.some((c) => c.name === "axonforge_sso"));
  await page.getByRole("link", { name: "Continue to AxonForge" }).click();
  await page.waitForURL(origin + "/profile");
  assert.equal(verified, true);
  console.log(
    "Cross-site PKCE callback, strict local session and invalid-state rejection passed.",
  );
} finally {
  if (browser) await browser.close();
  app.kill();
  server.close();
}
