import { test, expect } from "@playwright/test";
test("telemetry history uses read-only quality and observed date filters", async ({
  page,
}) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Telemetry history", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Telemetry history" }),
  ).toBeVisible();
  await expect(
    page.getByRole("columnheader", { name: "Observed at" }),
  ).toBeVisible();
  await expect(
    page.getByRole("columnheader", { name: "Provenance" }),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Create", exact: true }),
  ).toHaveCount(0);
  await page.getByRole("button", { name: "Filters", exact: true }).click();
  await page.getByLabel("Observed from", { exact: true }).fill("2026-01-01");
  await page.getByLabel("Observed to", { exact: true }).fill("2026-12-31");
  await page
    .getByRole("combobox", { name: "Quality", exact: true })
    .selectOption("bad");
  const response = page.waitForResponse(
    (r) =>
      r.url().includes("/api/backend/observations?") &&
      r.url().includes("observedFrom="),
  );
  await page.getByRole("button", { name: "Apply", exact: true }).click();
  expect((await response).status()).toBe(200);
  await expect(page.getByText("No matching records", { exact: true })).toBeVisible();
});
