import { expect, test } from "@playwright/test";
import { createHash } from "node:crypto";
import { writeFile } from "node:fs/promises";

test("gateway configuration release is scoped, signed and acknowledged by the device credential", async ({
  page,
}, testInfo) => {
  const base =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  const auth = await page.request.post(base + "identity/login", {
    data: { username: "e2e-admin", password },
  });
  expect(auth.ok()).toBeTruthy();
  const headers = { Authorization: "Bearer " + (await auth.json()).token };
  async function post(endpoint: string, data: unknown) {
    const r = await page.request.post(base + endpoint, { headers, data });
    expect(r.ok(), await r.text()).toBeTruthy();
    return r.json();
  }
  const site = await post("workspace/sites", {
    code: "EDGE-RELEASE-E2E",
    name: "Release fixture",
  });
  const gateway = await post("edge-management", {
    siteId: site.id,
    code: "EDGE-RELEASE-E2E",
    name: "Release fixture gateway",
  });
  const enrolled = await page.request.post(base + "edge/enroll", {
    headers: { Authorization: "EdgeEnrollment " + gateway.enrollmentCode },
  });
  expect(enrolled.ok()).toBeTruthy();
  const deviceHeaders = {
    Authorization: "Edge " + (await enrolled.json()).deviceToken,
  };

  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Gateway releases", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Edge configuration releases" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Find gateway").fill("EDGE-RELEASE-E2E");
  await expect(
    dialog
      .getByLabel("Gateway", { exact: true })
      .locator("option", { hasText: "EDGE-RELEASE-E2E" }),
  ).toHaveCount(1);
  await dialog.getByLabel("Gateway", { exact: true }).selectOption(gateway.id);
  await expect(dialog.getByText("No managed release yet.")).toBeVisible();
  await dialog
    .getByLabel("Offline configuration validity (hours)")
    .selectOption("1");
  await dialog.getByLabel("Approval reference").fill("E2E-APPROVED-1");
  await dialog.getByRole("checkbox").check();
  await dialog
    .getByRole("button", { name: "Issue release", exact: true })
    .click();
  await expect(
    page.getByRole("dialog").getByText("Not downloaded", { exact: true }),
  ).toBeVisible();
  await page.getByRole("dialog").getByRole("button", { name: "Close" }).click();

  const download = await page.request.get(base + "edge/configuration", {
    headers: deviceHeaders,
  });
  expect(download.ok()).toBeTruthy();
  const envelope = await download.json();
  const bytes = Buffer.from(envelope.payload, "base64");
  const cfg = JSON.parse(bytes.toString());
  expect(cfg.mode).toBe("read-only");
  expect(cfg.releaseSequence).toBe(1);
  expect(cfg.deviceId).toBe(gateway.id);
  expect(Date.parse(cfg.expiresAt) - Date.parse(cfg.issuedAt)).toBe(3600000);
  const payloadSha256 = createHash("sha256").update(bytes).digest("hex");
  const ack = { releaseId: cfg.releaseId, releaseSequence: 1, payloadSha256 };
  const rejected = await page.request.post(
    base + "edge/configuration/acknowledgement",
    { headers: deviceHeaders, data: { ...ack, payloadSha256: "0".repeat(64) } },
  );
  expect(rejected.status()).toBe(409);
  const accepted = await page.request.post(
    base + "edge/configuration/acknowledgement",
    { headers: deviceHeaders, data: ack },
  );
  expect(accepted.status()).toBe(204);
  await page.getByRole("button", { name: "Refresh", exact: true }).click();
  await expect(
    page
      .getByRole("row")
      .filter({ hasText: "E2E-APPROVED-1" })
      .getByText("acknowledged", { exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", {
      name: "View EDGE-RELEASE-E2E release 1",
      exact: true,
    })
    .click();
  await expect(
    page.getByRole("dialog").getByText(payloadSha256, { exact: true }),
  ).toBeVisible();
  await page.screenshot({
    path: testInfo.outputPath("edge-release-acknowledged.png"),
    fullPage: true,
  });
  await writeFile(
    testInfo.outputPath("edge-release-acknowledged.url.txt"),
    page.url(),
  );
  await page.getByRole("dialog").getByRole("button", { name: "Close" }).click();
  const second = await post("edge-releases", {
    edgeId: gateway.id,
    expectedGatewayVersion: gateway.version,
    previousReleaseId: cfg.releaseId,
    leaseHours: 6,
    approvalReference: "E2E-APPROVED-2",
  });
  await page.getByRole("button", { name: "Refresh", exact: true }).click();
  await page
    .getByRole("button", {
      name: "View EDGE-RELEASE-E2E release 1",
      exact: true,
    })
    .click();
  await page.getByRole("button", { name: "Compare and restore lease" }).click();
  const compare = page.getByRole("dialog");
  await expect(compare.getByText("6 hours", { exact: true })).toBeVisible();
  await expect(compare.getByText("1 hours", { exact: true })).toBeVisible();
  await compare.getByLabel("Approval reference").fill("E2E-ROLLBACK");
  await compare.getByRole("checkbox").check();
  await page.screenshot({
    path: testInfo.outputPath("rollback-comparison.png"),
    fullPage: true,
  });
  await writeFile(
    testInfo.outputPath("rollback-comparison.url.txt"),
    page.url(),
  );
  await compare.getByRole("button", { name: "Issue restored lease" }).click();
  await expect(page.getByRole("dialog")).toContainText("release 3");
  const latest = await (
    await page.request.get(base + "edge-releases/gateway/" + gateway.id, {
      headers,
    })
  ).json();
  expect(latest.release.restoreReleaseId).toBe(cfg.releaseId);
  expect(latest.release.id).not.toBe(second.id);
  await page.getByRole("dialog").getByRole("button", { name: "Close" }).click();
  await page.setViewportSize({ width: 360, height: 800 });
  await expect(
    page.getByRole("heading", { name: "Edge configuration releases" }),
  ).toBeVisible();
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth),
  ).toBeLessThanOrEqual(360);
  await page.screenshot({
    path: testInfo.outputPath("edge-releases-mobile.png"),
    fullPage: true,
  });
  await writeFile(
    testInfo.outputPath("edge-releases-mobile.url.txt"),
    page.url(),
  );
});
