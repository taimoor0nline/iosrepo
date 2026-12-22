import { expect, test } from "@playwright/test";
import { writeFile } from "node:fs/promises";

test("operations exposes explicit default-off alert monitoring without unsafe actions", async ({
  page,
}, testInfo) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page
    .getByLabel("Password", { exact: true })
    .fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Operations", exact: true }).click();
  const alerts = page
    .locator("section")
    .filter({ has: page.getByRole("heading", { name: "Operational alerts" }) });
  await expect(alerts).toContainText("Advisory email only");
  await expect(alerts).toContainText("Deployment worker");
  const headers = { Origin: new URL(page.url()).origin };
  const response = await page.request.get(
    "/api/backend/workspace/operational-alerts",
  );
  expect(response.ok()).toBeTruthy();
  const state = await response.json();
  expect(state.enabled).toBe(false);
  expect(state.lanes).toEqual([]);
  if (!state.workerEnabled || !state.emailEnabled) {
    await expect(
      alerts.getByRole("button", {
        name: "Enable alerts to my verified email",
      }),
    ).toHaveCount(0);
    const denied = await page.request.put(
      "/api/backend/workspace/operational-alerts",
      { headers, data: { enabled: true, version: state.version } },
    );
    expect(denied.status()).toBe(503);
  } else {
    // An enabled deployment still requires an administrator's independently verified recipient.
    const me = await (
      await page.request.get("/api/backend/identity/me")
    ).json();
    const recipientPath = "/api/backend/email/recipients/" + me.actorId;
    let recipient = await (await page.request.get(recipientPath)).json();
    if (recipient.address) {
      const clear = await page.request.put(recipientPath, {
        headers,
        data: { address: null, verified: true, version: recipient.version },
      });
      expect(clear.ok()).toBeTruthy();
      recipient = await (await page.request.get(recipientPath)).json();
    }
    await alerts
      .getByRole("button", { name: "Enable alerts to my verified email" })
      .click();
    await expect(alerts).toContainText("Verify your email address");
    const verify = await page.request.put(recipientPath, {
      headers,
      data: {
        address: "alerts-fixture@example.invalid",
        verified: true,
        version: recipient.version,
      },
    });
    expect(verify.ok()).toBeTruthy();
    await alerts
      .getByRole("button", { name: "Enable alerts to my verified email" })
      .click();
    await expect(alerts).toContainText("Verified administrator");
    await expect(
      alerts.getByRole("button", { name: "Disable alerts" }),
    ).toBeVisible();
    await expect
      .poll(
        async () => {
          const current = await (
            await page.request.get("/api/backend/workspace/operational-alerts")
          ).json();
          return current.lanes.length;
        },
        { timeout: 45000 },
      )
      .toBe(4);
    await page.getByRole("button", { name: "Refresh", exact: true }).click();
    await expect(alerts).toContainText("Initial notification");
  }
  await page.setViewportSize({ width: 360, height: 800 });
  await expect(
    alerts.getByRole("heading", { name: "Operational alerts" }),
  ).toBeVisible();
  expect(
    await page.evaluate(() => document.documentElement.scrollWidth),
  ).toBeLessThanOrEqual(360);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.screenshot({
    path: testInfo.outputPath("operational-alerts.png"),
    fullPage: true,
  });
  await writeFile(
    testInfo.outputPath("operational-alerts.url.txt"),
    page.url(),
  );
  if (state.workerEnabled && state.emailEnabled) {
    await alerts.getByRole("button", { name: "Disable alerts" }).click();
    await expect(
      alerts.getByRole("button", {
        name: "Enable alerts to my verified email",
      }),
    ).toBeVisible();
  }
});
