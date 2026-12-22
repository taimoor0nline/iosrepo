import { expect, test } from "@playwright/test";
import { randomBytes, randomUUID } from "node:crypto";
import { once } from "node:events";
import { writeFile } from "node:fs/promises";
import { createServer } from "node:http";

test("workspace verifies its product and directory and flags an unmatched CorePlatform receipt", async ({
  page,
}, testInfo) => {
  expect(process.env.Commercial__BaseUrl).toBe("http://127.0.0.1:5190");
  const tenantId = "44444444-4444-4444-8444-444444444444";
  const productCode = "AXONFORGE";
  const metricCode = "axonforge.samples";
  const featureCode = "axonforge.capture";
  const day = new Date().toISOString().slice(0, 10);
  const productKey = "sk_" + randomBytes(24).toString("hex");
  const claims = {
    tenant_id: tenantId,
    exp: Math.floor(Date.now() / 1000) + 300,
  };
  // Only this loopback test provider accepts this disposable read credential.
  const token =
    "fixture." +
    Buffer.from(JSON.stringify(claims)).toString("base64url") +
    "." +
    randomBytes(24).toString("base64url");
  const options = { mode: 0o600, flag: "wx" };
  await writeFile(
    process.env.Commercial__Mappings__0__KeyFile!,
    productKey,
    options,
  );
  await writeFile(
    process.env.Commercial__Mappings__0__UsageReadTokenFile!,
    token,
    options,
  );

  const root = "/api/v1/product-integration/";
  const usage =
    "/api/v1/usage?metricCode=" + metricCode + "&from=" + day + "&to=" + day;
  const rejected: number[] = [];
  const provider = createServer((req, res) => {
    function reject(status: number) {
      rejected.push(status);
      res.writeHead(status).end();
    }
    function send(data: unknown) {
      res.writeHead(200, { "Content-Type": "application/json" });
      res.end(JSON.stringify(data));
    }
    if (req.method !== "GET" || req.headers.cookie) return reject(405);
    if (req.url === usage) {
      if (
        req.headers.authorization !== "Bearer " + token ||
        req.headers["x-api-key"] ||
        req.headers["x-product-code"]
      )
        return reject(401);
      return send({
        success: true,
        data: [
          {
            publicId: randomUUID(),
            metricCode,
            quantity: 1,
            periodDate: day,
            source: "product-app",
            referenceId: randomUUID().replaceAll("-", ""),
          },
        ],
        error: null,
      });
    }
    if (
      req.headers["x-product-code"] !== productCode ||
      req.headers["x-api-key"] !== productKey ||
      req.headers.authorization
    )
      return reject(403);
    const issuedAt = new Date();
    const expiresAt = new Date(issuedAt.getTime() + 120000);
    if (req.url === root + "tenants/" + tenantId + "/lifecycle")
      return send({
        tenantId,
        productCode,
        status: "active",
        subscriptionStatus: "active",
        active: true,
        issuedAt,
        expiresAt,
        revision: "test-1",
      });
    if (req.url === root + "entitlements/" + tenantId + "/" + featureCode)
      return send({
        tenantId,
        productCode,
        featureCode,
        enabled: true,
        ceiling: 50,
        expiresAt,
      });
    if (req.url === root + "identity/" + tenantId + "/snapshot")
      return send({
        tenantId,
        provider: "coreplatform-saas",
        revision: "a".repeat(64),
        issuedAt,
        entries: [
          {
            subject: randomUUID(),
            displayName: "Fixture member",
            active: true,
          },
        ],
      });
    reject(404);
  });
  provider.listen(5190, "127.0.0.1");
  await once(provider, "listening");
  try {
    await page.goto("/login");
    await page.getByLabel("Username").fill("e2e-admin");
    await page
      .getByLabel("Password", { exact: true })
      .fill(process.env.AXONFORGE_E2E_PASSWORD!);
    await page.getByRole("button", { name: "Sign in" }).click();
    await page.getByRole("link", { name: "Workspace", exact: true }).click();
    await expect(page.getByText("Entitled", { exact: true })).toBeVisible();
    await expect(page.getByText(featureCode, { exact: true })).toBeVisible();
    await expect(page.getByText("verified", { exact: true })).toBeVisible();
    await expect(page.getByText(metricCode, { exact: true })).toBeVisible();
    await page.getByLabel("From (UTC)").fill(day);
    await page.getByLabel("Through (UTC)").fill(day);
    await page.getByRole("button", { name: "Compare usage" }).click();
    await expect(
      page.getByText("Review the missing, unexpected or conflicting receipts."),
    ).toBeVisible();
    await expect(
      page
        .getByText("Unexpected at CorePlatform", { exact: true })
        .locator("..")
        .getByRole("definition"),
    ).toHaveText("1");
    await expect(
      page
        .getByText("Matched", { exact: true })
        .locator("..")
        .getByRole("definition"),
    ).toHaveText("0");
    await page.screenshot({
      path: testInfo.outputPath("usage-reconciliation.png"),
      fullPage: true,
    });
    await writeFile(
      testInfo.outputPath("usage-reconciliation.url.txt"),
      page.url(),
    );
    expect(rejected).toEqual([]);
    const html = await page.content();
    expect(
      [productKey, token, "Fixture member"].some((s) => html.includes(s)),
    ).toBe(false);
  } finally {
    provider.close();
    provider.closeAllConnections();
  }
});
