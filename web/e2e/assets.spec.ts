import { test, expect } from "@playwright/test";
test("asset and observation mapping lifecycle are connected to PostgreSQL", async ({
  page,
}) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Sites", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Sites", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("ASSET-SITE");
  await page.getByLabel("Name", { exact: true }).fill("Asset lab");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Asset lab", exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Assets", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Assets", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("MOTOR-ASSET");
  await page
    .getByLabel("Site", { exact: true })
    .selectOption({ label: "Asset lab (ASSET-SITE)" });
  await page.getByLabel("Name", { exact: true }).fill("Motor fixture");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Motor fixture", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Edit MOTOR-ASSET", exact: true })
    .click();
  await page.getByLabel("Name", { exact: true }).fill("Motor fixture revised");
  await page
    .getByRole("combobox", { name: "Registration status", exact: true })
    .selectOption("active");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Motor fixture revised", exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Gateways", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Gateways", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("ASSET-GW");
  await page.getByLabel("Name", { exact: true }).fill("Asset gateway");
  await page
    .getByLabel("Site", { exact: true })
    .selectOption({ label: "Asset lab (ASSET-SITE)" });
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Enrollment code" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Close dialog", exact: true }).click();
  await page
    .getByRole("link", { name: "Observation channels", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Observation channels", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Code", { exact: true }).fill("MOTOR-TEMP");
  await page.getByLabel("Name", { exact: true }).fill("Motor temperature");
  await page
    .getByLabel("Asset", { exact: true })
    .selectOption({ label: "Motor fixture revised (MOTOR-ASSET)" });
  await page
    .getByLabel("Gateway", { exact: true })
    .selectOption({ label: "Asset gateway (ASSET-GW)" });
  await page
    .getByLabel("Approved gateway signal reference", { exact: true })
    .fill("motor.temperature");
  await page.getByLabel("Unit", { exact: true }).fill("Cel");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "MOTOR-TEMP", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Approve MOTOR-TEMP", exact: true })
    .click();
  await page
    .getByLabel("Approval reference", { exact: true })
    .fill("FIXTURE-APPROVAL");
  await page.getByRole("button", { name: "Approve", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "approved", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Retire MOTOR-TEMP", exact: true })
    .click();
  await page.getByRole("button", { name: "Retire", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "retired", exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Assets", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Assets", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Archive MOTOR-ASSET", exact: true })
    .click();
  await page.getByRole("button", { name: "Archive", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "inactive", exact: true }),
  ).toBeVisible();
});
