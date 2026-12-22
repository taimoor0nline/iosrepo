import { writeFile } from "node:fs/promises";
import { expect, test, type Page } from "@playwright/test";

const password = "Fixture delegated designer account 28";
const adminPassword =
  process.env.AXONFORGE_E2E_PASSWORD ||
  "Fixture only administrator password 42";

async function login(page: Page, username: string, secret: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password", { exact: true }).fill(secret);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "Profile", exact: true }),
  ).toBeVisible();
}

test("INT28 grant a second workspace role and withdraw only its management permissions", async ({
  page,
  browser,
  baseURL,
}, testInfo) => {
  const suffix = Date.now().toString();
  const username = "028-designer-" + suffix;
  const viewer = "028 Read " + suffix;
  const engineering = "028 Engineering " + suffix;
  await login(page, "e2e-admin", adminPassword);
  await page.goto("/roles");
  const create = page.getByRole("button", { name: "Create", exact: true });
  const dialog = page.getByRole("dialog");
  const save = dialog.getByRole("button", { name: "Save", exact: true });
  for (const [name, permission] of [
    [viewer, "registry.read"],
    [engineering, "engineering.manage"],
  ]) {
    await create.click();
    await dialog.getByLabel("Role name").fill(name);
    await dialog.getByLabel(permission, { exact: true }).check();
    await save.click();
    await expect(page.getByRole("cell", { name, exact: true })).toBeVisible();
  }
  await page.goto("/users");
  await create.click();
  await dialog.getByLabel("Username", { exact: true }).fill(username);
  await dialog.getByLabel("Display name", { exact: true }).fill(username);
  await dialog
    .getByLabel("Initial password (at least 15 characters)")
    .fill(password);
  await dialog
    .getByRole("combobox", { name: "Role", exact: true })
    .selectOption({ label: viewer });
  await dialog
    .getByRole("combobox", { name: "Additional role", exact: true })
    .selectOption({ label: engineering });
  await expect(
    dialog.getByRole("checkbox", { name: engineering }),
  ).toBeChecked();
  await save.click();
  await expect(
    page.getByRole("cell", { name: viewer + ", " + engineering, exact: true }),
  ).toBeVisible();

  const user = await browser.newPage({ baseURL });
  try {
    await login(user, username, password);
    await expect(
      user.getByRole("link", { name: "Users", exact: true }),
    ).toHaveCount(0);
    const userCreate = user.getByRole("button", {
      name: "Create",
      exact: true,
    });
    await user.goto("/equipment-profiles");
    await expect(userCreate).toBeVisible();
    await user.goto("/advisory-rules");
    await expect(
      user.getByRole("heading", { name: "Advisory rules", exact: true }),
    ).toBeVisible();
    await expect(userCreate).toHaveCount(0);
    await page.getByRole("button", { name: "Edit " + username }).click();
    const assigned = dialog.getByRole("checkbox", { name: engineering });
    await assigned.click();
    await expect(assigned).toHaveCount(0);
    await save.click();
    await expect(
      page.getByRole("cell", { name: viewer, exact: true }),
    ).toBeVisible();
    await user.reload();
    await expect(user).toHaveURL(/\/login$/);
    await login(user, username, password);
    await user.goto("/equipment-profiles");
    await expect(
      user.getByRole("heading", { name: "Equipment profiles", exact: true }),
    ).toBeVisible();
    await expect(userCreate).toHaveCount(0);
    expect(
      (
        await user.request.get("/api/backend/workspace/provider-recovery")
      ).status(),
    ).toBe(403);
    expect(
      (
        await user.request.get("/api/backend/workspace/operational-alerts")
      ).status(),
    ).toBe(403);
    expect(
      (await user.request.get("/api/backend/vision-releases")).status(),
    ).toBe(403);
    expect(
      (await user.request.get("/api/backend/edge-releases")).status(),
    ).toBe(403);
    await expect(
      user.getByRole("link", { name: "Gateway releases", exact: true }),
    ).toHaveCount(0);
    await expect(
      user.getByRole("link", { name: "Operations", exact: true }),
    ).toHaveCount(0);
    await expect(
      user.getByRole("link", { name: "Vision releases", exact: true }),
    ).toHaveCount(0);
    await page.screenshot({
      path: testInfo.outputPath("workspace-role-revoked.png"),
      fullPage: true,
    });
    await writeFile(
      testInfo.outputPath("workspace-role-revoked.url.txt"),
      page.url(),
    );
    await user.screenshot({
      path: testInfo.outputPath("restricted-equipment.png"),
      fullPage: true,
    });
    await writeFile(
      testInfo.outputPath("restricted-equipment.url.txt"),
      user.url(),
    );
  } finally {
    await user.close();
  }
});
