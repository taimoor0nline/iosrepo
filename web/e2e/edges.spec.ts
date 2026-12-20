import { test, expect } from "@playwright/test";
test("gateway enrollment and credential lifecycle use shared administration grid", async ({
  page,
}) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Sites", exact: true }).click();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("EDGE-SITE");
  await page.getByLabel("Name", { exact: true }).fill("Edge test site");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.getByText("Edge test site", { exact: true })).toBeVisible();
  await page.getByRole("link", { name: "Gateways", exact: true }).click();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("GW-UI");
  await page.getByLabel("Name", { exact: true }).fill("Workshop gateway");
  await page
    .getByLabel("Site", { exact: true })
    .selectOption({ label: "Edge test site (EDGE-SITE)" });
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByText("Enrollment code", { exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Close dialog", exact: true }).click();
  await expect(
    page.getByText("Workshop gateway", { exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Edit GW-UI", exact: true }).click();
  await page
    .getByLabel("Name", { exact: true })
    .fill("Renamed workshop gateway");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Renamed workshop gateway", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "View GW-UI", exact: true }).click();
  await expect(
    page.getByRole("dialog").getByText("Connection", { exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Close dialog", exact: true }).click();
  await page.getByRole("button", { name: "Revoke GW-UI", exact: true }).click();
  await page.getByRole("button", { name: "Revoke", exact: true }).click();
  await expect(
    page
      .getByRole("row")
      .filter({ has: page.getByRole("cell", { name: "GW-UI", exact: true }) })
      .getByRole("cell", { name: "revoked", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Issue enrollment GW-UI", exact: true })
    .click();
  await page.getByRole("button", { name: "Issue code", exact: true }).click();
  await expect(
    page.getByText("Enrollment code", { exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Close dialog", exact: true }).click();
  await expect(
    page
      .getByRole("row")
      .filter({ has: page.getByRole("cell", { name: "GW-UI", exact: true }) })
      .getByRole("cell", { name: "pending", exact: true }),
  ).toBeVisible();
});
