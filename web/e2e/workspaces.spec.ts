import { expect, test } from "@playwright/test";

test("workspace administration uses shared CRUD and scoped relations", async ({
  page,
}) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page
    .getByLabel("Password", { exact: true })
    .fill(
      process.env.AXONFORGE_E2E_PASSWORD ||
        "Fixture only administrator password 42",
    );
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Workspace", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Workspace", exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Teams", exact: true }).click();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("E2E-R05");
  await page.getByLabel("Name", { exact: true }).fill("E2E Engineering");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "E2E Engineering", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "View E2E Engineering" }).click();
  await expect(page.getByRole("dialog")).toContainText("Created by");
  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "Edit E2E Engineering" }).click();
  await page
    .getByLabel("Name", { exact: true })
    .fill("E2E Engineering Updated");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "E2E Engineering Updated", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Delete E2E Engineering Updated" })
    .click();
  await page.getByRole("button", { name: "Confirm", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "E2E Engineering Updated", exact: true }),
  ).toHaveCount(0);
});
