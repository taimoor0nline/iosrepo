// Only against the throwaway Compose fixture. Test the production cookie policy
// through a loopback TLS terminator, with a fresh key pinned by this browser.
import assert from "node:assert/strict";
import { createHash, createPublicKey, randomUUID } from "node:crypto";
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import http from "node:http";
import https from "node:https";
import { chromium, expect } from "@playwright/test";

if (
  process.env.CI !== "true" ||
  !process.env.COMPOSE_PROJECT_NAME?.startsWith("axonforge_smoke_")
) {
  throw Error("Run through the disposable Compose smoke test");
}

const origin = "https://127.0.0.1:3443";
const output = process.env.AXONFORGE_BROWSER_EVIDENCE_DIR;
const evidence = output && mkdtempSync(join(output, "compose-"));
const shots = [];
const keyDir = mkdtempSync(join(tmpdir(), "axonforge-tls-"));
let browser, proxy;

function tlsProxy() {
  const file = join(keyDir, "server.key");
  const cert = execFileSync(
    "openssl",
    [
      "req",
      "-x509",
      "-newkey",
      "ec",
      "-pkeyopt",
      "ec_paramgen_curve:P-256",
      "-nodes",
      "-days",
      "1",
      "-subj",
      "/CN=127.0.0.1",
      "-addext",
      "subjectAltName=IP:127.0.0.1",
      "-keyout",
      file,
    ],
    { stdio: ["ignore", "pipe", "pipe"] },
  );
  const key = readFileSync(file);
  const pin = createHash("sha256")
    .update(createPublicKey(cert).export({ type: "spki", format: "der" }))
    .digest("base64");
  const server = https.createServer({ cert, key }, (req, res) => {
    if (req.headers.host !== "127.0.0.1:3443" || !req.url?.startsWith("/")) {
      res.writeHead(400).end();
      return;
    }
    const upstream = http.request(
      {
        hostname: "127.0.0.1",
        port: 3000,
        path: req.url,
        method: req.method,
        headers: {
          ...req.headers,
          "x-forwarded-proto": "https",
          "x-forwarded-host": req.headers.host,
        },
        timeout: 45000,
      },
      (response) => {
        res.writeHead(response.statusCode, response.headers);
        response.pipe(res);
      },
    );
    upstream.on("timeout", () => upstream.destroy());
    upstream.on("error", () => {
      if (!res.headersSent) res.writeHead(502);
      res.end();
    });
    res.on("close", () => upstream.destroy());
    req.pipe(upstream);
  });
  return { server, pin, cert };
}

const errors = [];
const users = [
  [
    "overlay-fixture",
    "Fixture only password for overlay 42",
    "11111111-1111-4111-8111-111111111111",
  ],
  [
    "qa-other",
    "Fixture only password for QA other 43",
    "55555555-5555-4555-8555-555555555555",
  ],
];
async function capture(page, name) {
  await page.evaluate(() => document.fonts.ready);
  const url = new URL(page.url());
  assert.equal(url.origin, origin);
  assert.equal(url.hash + url.search, "");
  assert.equal(
    await page
      .locator('input[type="password"],textarea')
      .evaluateAll((nodes) => nodes.some((n) => n.value)),
    false,
  );
  await expect(
    page.getByRole("main").getByRole("alert").filter({ hasText: /\S/ }),
  ).toHaveCount(0);
  if (evidence)
    await page.screenshot({
      path: join(evidence, name + ".png"),
      fullPage: true,
      animations: "disabled",
    });
  shots.push({ name, url: url.href, width: page.viewportSize().width });
}
// Browser requests use the pinned origin even for access-denied checks.
async function status(page, path, method = "GET") {
  return page.evaluate(
    async ({ path, method }) => {
      const response = await fetch("/api/backend/" + path, {
        method,
        cache: "no-store",
      });
      return response.status;
    },
    { path, method },
  );
}
async function signIn(index) {
  const [user, password, org] = users[index];
  const context = await browser.newContext({
    baseURL: origin,
    viewport: { width: 1440, height: 960 },
  });
  await context.route("**/*", (route) => {
    if (new URL(route.request().url()).origin !== origin) {
      errors.push("unexpected external request");
      return route.abort();
    }
    return route.continue();
  });
  const page = await context.newPage();
  page.setDefaultTimeout(45000);
  page.on("pageerror", () => errors.push("page error"));
  page.on("response", (res) => {
    if (res.status() >= 500)
      errors.push("HTTP " + res.status() + " " + new URL(res.url()).pathname);
  });
  const login = await page.goto("/login");
  assert.equal(login.status(), 200);
  const headers = login.headers();
  assert.match(headers["content-security-policy"], /script-src [^;]*'nonce-/);
  assert.match(headers["strict-transport-security"], /^max-age=31536000/);
  await page.getByLabel("Username").waitFor();
  if (index === 0) await capture(page, "login");
  await page.getByLabel("Username").fill(user);
  await page.getByLabel("Password", { exact: true }).fill(password);
  const exchange = page.waitForResponse(
    (r) => r.url() === origin + "/api/backend/identity/login",
  );
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  assert.equal((await exchange).status(), 200);
  await page.getByRole("heading", { name: "Profile", exact: true }).waitFor();
  const cookies = (await context.cookies()).filter(
    (c) => c.name === "axonforge_session",
  );
  assert.equal(cookies.length, 1);
  assert.ok(
    cookies[0].secure &&
      cookies[0].httpOnly &&
      cookies[0].sameSite === "Strict",
  );
  assert.equal(
    await page.evaluate(() => document.cookie.includes("axonforge_session")),
    false,
  );
  const organization = await page.evaluate(async () => {
    const response = await fetch("/api/backend/identity/me", {
      cache: "no-store",
    });
    return response.ok ? (await response.json()).organizationId : null;
  });
  assert.equal(organization, org);
  assert.equal(await status(page, "platform/workspaces"), 403);
  console.log("Verified secure session for fixture", index + 1);
  return page;
}
async function navigate(page, title) {
  await page.getByRole("link", { name: title, exact: true }).click();
  await page.getByRole("heading", { name: title, exact: true }).waitFor();
  await page.locator('[aria-busy="false"] table').waitFor();
}
async function checkFleet(page, assetId) {
  const response = () =>
    page.waitForResponse(
      (r) => new URL(r.url()).pathname === "/api/backend/fleet",
    );
  const first = response();
  await navigate(page, "Fleet monitoring");
  const list = await (await first).json();
  assert.equal(list.page, 1);
  // The load fixture created 120 assets in this workspace before the UI write.
  assert.equal(list.totalCount, 121);
  assert.equal(list.items[0].id, assetId);
  assert.equal(list.items[0].dataStatus, "no-data");
  const next = response();
  await page.getByRole("button", { name: "Next page" }).click();
  const second = await (await next).json();
  assert.equal(second.page, 2);
  assert.equal(second.totalCount, list.totalCount);
  assert.equal(second.items.length, list.pageSize);
  const ids = [...list.items, ...second.items].map((item) => item.id);
  assert.equal(new Set(ids).size, 2 * list.pageSize);
  await page
    .getByRole("cell", { name: second.items[0].code, exact: true })
    .waitFor();
  await page.getByRole("button", { name: "First page" }).click();
  await page
    .getByRole("button", { name: "View Inspection motor", exact: true })
    .click();
  await page.getByRole("heading", { name: "Inspection motor" }).waitFor();
  await page.getByText("No good data", { exact: true }).waitFor();
  await capture(page, "fleet");
}
// Use the same trusted certificate for checks that need an explicit Origin or
// the old cookie after Chromium has cleared it. Never store the cookie on disk.
async function sessionCookie(page) {
  const cookie = (await page.context().cookies(origin)).find(
    (c) => c.name === "axonforge_session",
  );
  assert.ok(cookie);
  return cookie.name + "=" + cookie.value;
}
function sessionStatus(cert, cookie, rejectedOrigin = false) {
  return new Promise((resolve, reject) => {
    const req = https.request(
      origin + "/api/backend/identity/" + (rejectedOrigin ? "logout" : "me"),
      {
        ca: cert,
        method: rejectedOrigin ? "POST" : "GET",
        timeout: 45000,
        headers: {
          Origin: rejectedOrigin ? "https://untrusted.invalid" : origin,
          Cookie: cookie,
        },
      },
      (res) => {
        res.resume();
        resolve(res.statusCode);
      },
    );
    req
      .on("timeout", () => req.destroy())
      .on("error", reject)
      .end();
  });
}
async function logout(page, cert) {
  const cookie = await sessionCookie(page);
  assert.equal(await sessionStatus(cert, cookie), 200);
  await page.getByRole("button", { name: "Sign out", exact: true }).click();
  await page.waitForURL(origin + "/login");
  assert.equal(await status(page, "identity/me"), 401);
  assert.equal(await sessionStatus(cert, cookie), 401);
  assert.equal(
    (await page.context().cookies()).some(
      (c) => c.name === "axonforge_session",
    ),
    false,
  );
}
try {
  const { server, pin, cert } = tlsProxy();
  proxy = server;
  await new Promise((resolve, reject) =>
    server.once("error", reject).listen(3443, "127.0.0.1", resolve),
  );
  browser = await chromium.launch({
    executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE || undefined,
    args: ["--ignore-certificate-errors-spki-list=" + pin],
  });
  const a = await signIn(0);
  // A denied cross-origin logout must leave the valid session intact.
  const denial = await sessionStatus(cert, await sessionCookie(a), true);
  assert.equal(denial, 403);
  assert.equal(await status(a, "identity/me"), 200);
  const key = randomUUID().slice(0, 8).toUpperCase();
  await navigate(a, "Sites");
  await a.getByRole("button", { name: "Create", exact: true }).click();
  await a.getByLabel("Code", { exact: true }).fill("QA-" + key);
  await a.getByLabel("Name", { exact: true }).fill("Inspection bay");
  await a.getByRole("button", { name: "Save", exact: true }).click();
  await a.getByRole("cell", { name: "QA-" + key, exact: true }).waitFor();
  await capture(a, "sites");
  await navigate(a, "Assets");
  await a.getByRole("button", { name: "Create", exact: true }).click();
  await a.getByLabel("Code", { exact: true }).fill("M-" + key);
  await a
    .getByLabel("Site", { exact: true })
    .selectOption({ label: "Inspection bay (QA-" + key + ")" });
  await a.getByLabel("Name", { exact: true }).fill("Inspection motor");
  const created = a.waitForResponse(
    (r) =>
      r.request().method() === "POST" &&
      r.url() === origin + "/api/backend/assets",
  );
  await a.getByRole("button", { name: "Save", exact: true }).click();
  const row = await created;
  assert.equal(row.status(), 201);
  const id = (await row.json()).id;
  assert.match(id, /^[a-f0-9-]{36}$/);
  await a.getByRole("dialog").waitFor({ state: "hidden" });
  async function filter(page, total) {
    const search = "M-" + key;
    await page.getByLabel("Search", { exact: true }).fill(search);
    const result = page.waitForResponse(
      (r) =>
        new URL(r.url()).pathname === "/api/backend/assets" &&
        new URL(r.url()).searchParams.get("search") === search,
    );
    await page.getByRole("button", { name: "Apply", exact: true }).click();
    const list = await (await result).json();
    assert.equal(list.totalCount, total);
    assert.deepEqual(
      list.items.map((x) => x.id),
      total ? [id] : [],
    );
    await page.locator('[aria-busy="false"] table').waitFor();
  }
  await filter(a, 1);
  await a
    .getByRole("cell", { name: "Inspection motor", exact: true })
    .waitFor();
  await capture(a, "asset");
  for (const width of [360, 768, 1024, 1440]) {
    await a.setViewportSize({ width, height: 960 });
    await expect
      .poll(() => a.evaluate(() => document.documentElement.scrollWidth))
      .toBeLessThanOrEqual(width);
  }
  const b = await signIn(1);
  await navigate(b, "Assets");
  await filter(b, 0);
  await b.getByText("No matching records", { exact: true }).waitFor();
  assert.equal(await status(b, "assets/" + id), 404);
  assert.equal(await status(a, "assets/" + id), 200);
  await capture(b, "isolated");
  await checkFleet(a, id);
  await navigate(a, "Roles");
  await capture(a, "roles");
  await navigate(a, "Invitations");
  await a.getByText(/seats used/).waitFor();
  await capture(a, "invitations");
  await logout(b, cert);
  await logout(a, cert);
  assert.deepEqual(errors, []);
  if (evidence)
    writeFileSync(join(evidence, "pages.json"), JSON.stringify(shots, null, 2));
  console.log(
    "Compose Playwright passed: HTTPS, cookie flags, origin checks, two isolated organizations, asset creation, responsive layout, fleet paging, roles, invitations and session revocation.",
  );
} finally {
  await browser?.close();
  proxy?.closeAllConnections();
  proxy?.close();
  rmSync(keyDir, { recursive: true, force: true });
}
