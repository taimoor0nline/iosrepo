import { expect, test } from "@playwright/test";

test("equipment profile revision is reviewed and locked through the real registry", async ({
  page,
}) => {
  const path =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  const response = await page.request.post(path + "identity/login", {
    data: { username: "e2e-admin", password },
  });
  expect(response.ok()).toBeTruthy();
  const headers = { Authorization: "Bearer " + (await response.json()).token };
  const site = await page.request.post(path + "workspace/sites", {
    headers,
    data: { code: "PROFILE-E2E", name: "Profile workshop" },
  });
  expect(site.ok()).toBeTruthy();
  const asset = await page.request.post(path + "assets", {
    headers,
    data: {
      siteId: (await site.json()).id,
      code: "PROFILE-ASSET",
      name: "Profile fixture",
      status: "planned",
    },
  });
  expect(asset.ok()).toBeTruthy();
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Equipment profiles", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Equipment profiles", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page
    .getByLabel("Asset", { exact: true })
    .selectOption({ label: "Profile fixture (PROFILE-ASSET)" });
  await page.getByLabel("Name", { exact: true }).fill("Motor documentation");
  await page.getByLabel("Manufacturer", { exact: true }).fill("Virtual maker");
  await page.getByLabel("Model", { exact: true }).fill("V1");
  await page
    .getByLabel("Document / SOP reference", { exact: true })
    .fill("FIXTURE-SOP");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await page
    .getByRole("button", { name: "Edit Motor documentation", exact: true })
    .click();
  await page.getByLabel("Model", { exact: true }).fill("V2");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "V2", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Approve Motor documentation", exact: true })
    .click();
  await page
    .getByLabel("Approval reference", { exact: true })
    .fill("VIRTUAL-REVIEW");
  await page.getByRole("button", { name: "Approve", exact: true }).click();
  const row = page
    .getByRole("row")
    .filter({
      has: page.getByRole("cell", { name: "Motor documentation", exact: true }),
    })
    .filter({ has: page.getByRole("cell", { name: "1", exact: true }) });
  await expect(
    row.getByRole("cell", { name: "approved", exact: true }),
  ).toBeVisible();
  await expect(
    row.getByRole("button", { name: "Edit Motor documentation", exact: true }),
  ).toHaveCount(0);
  await row
    .getByRole("button", { name: "View Motor documentation", exact: true })
    .click();
  await expect(page.getByText("VIRTUAL-REVIEW", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Close dialog", exact: true }).click();
  await row
    .getByRole("button", {
      name: "Reuse profile Motor documentation",
      exact: true,
    })
    .click();
  await page.getByLabel("New revision", { exact: true }).fill("2");
  await page
    .getByLabel("Compatibility review reference", { exact: true })
    .fill("E2E-COMPAT");
  await page.getByRole("button", { name: "Create draft", exact: true }).click();
  const copied = page
    .getByRole("row")
    .filter({
      has: page.getByRole("cell", { name: "Motor documentation", exact: true }),
    })
    .filter({ has: page.getByRole("cell", { name: "2", exact: true }) });
  await expect(
    copied.getByRole("cell", { name: "draft", exact: true }),
  ).toBeVisible();
  await copied
    .getByRole("button", { name: "View Motor documentation", exact: true })
    .click();
  await expect(page.getByText("E2E-COMPAT", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Close dialog", exact: true }).click();
  await row
    .getByRole("button", { name: "Retire Motor documentation", exact: true })
    .click();
  await page.getByRole("button", { name: "Retire", exact: true }).click();
  await expect(
    row.getByRole("cell", { name: "retired", exact: true }),
  ).toBeVisible();
});
