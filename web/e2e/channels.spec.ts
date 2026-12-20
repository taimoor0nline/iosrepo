import { test, expect } from "@playwright/test";
test("observation channels use the shared register and full-page draft entry", async ({
  page,
}) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Observation channels", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Observation channels", exact: true }),
  ).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Code" })).toBeVisible();
  await expect(
    page.getByRole("columnheader", { name: "Created by" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Create observation channel" }),
  ).toBeVisible();
  await page
    .getByRole("combobox", { name: "Protocol", exact: true })
    .selectOption("opc-ua");
  await page.getByLabel("Code", { exact: true }).fill("TEMP-001");
  await page
    .getByLabel("Minimum interval (seconds)", { exact: true })
    .fill("10");
  await expect(
    page.getByRole("button", { name: "Save", exact: true }),
  ).toBeVisible();
  page.once("dialog", (d) => d.accept());
  await page.getByRole("button", { name: "Cancel", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Observation channels", exact: true }),
  ).toBeVisible();
});
