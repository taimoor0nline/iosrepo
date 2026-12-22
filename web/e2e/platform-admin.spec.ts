import { test, expect, type Locator, type Page } from "@playwright/test";
import { readFile, writeFile } from "node:fs/promises";

// This cohort uses a separately provisioned platform account with a three-seat workspace.
test.skip(
  process.env.AXONFORGE_E2E_PLATFORM !== "1",
  "Requires platform fixture",
);
test.use({ trace: "off", screenshot: "off", video: "off" });

const password = "Fixture only workspace member password 87";
const viewer = "Forge reader";
const delegate = "Forge inviter";

async function signIn(page: Page, username: string, secret = password) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password", { exact: true }).fill(secret);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "Profile", exact: true }),
  ).toBeVisible();
}

async function account(page: Page | Locator, username: string) {
  await page.getByLabel("Username", { exact: true }).fill(username);
  await page
    .getByLabel("Display name", { exact: true })
    .fill("Fixture " + username);
}

async function newPassword(page: Page) {
  await page.getByLabel("New password (at least 15 characters)").fill(password);
  await page.getByLabel("Confirm password").fill(password);
}

async function responsive(page: Page) {
  for (const width of [360, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    await expect
      .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
      .toBeLessThanOrEqual(width);
  }
}

async function issue(page: Page, username: string) {
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await account(page.getByRole("dialog"), username);
  const roles = page.getByRole("combobox", { name: "Role", exact: true });
  await roles.selectOption({ label: viewer });
  // No delegate may grant another invitation manager role.
  if (username === "host-member")
    await expect(roles.locator("option", { hasText: delegate })).toHaveCount(0);
  await page.getByRole("button", { name: "Create link" }).click();
  const link = await page.getByLabel("Credential").inputValue();
  const url = new URL(link);
  expect(
    url.origin === new URL(page.url()).origin &&
      url.pathname === "/invite" &&
      !url.search &&
      /^#[0-9a-f]{64}$/.test(url.hash),
  ).toBe(true);
  await page.getByRole("button", { name: "Done" }).click();
  await expect(
    page.getByRole("button", { name: "Revoke " + username }),
  ).toBeVisible();
  return link;
}

test("platform administrators provision organizations, rename them and add isolated workspaces", async ({
  page,
}, testInfo) => {
  await signIn(page, "host-admin", process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("link", { name: "Organizations", exact: true }).click();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await expect(page.getByLabel("Mapped workspace ID")).toHaveCount(0);
  await page.getByLabel("Organization name").fill("Forge Site");
  await page.getByLabel("Workspace name").fill("Test Bay");
  await account(page, "forge-test-admin");
  await newPassword(page);
  await responsive(page);
  await page.getByRole("button", { name: "Create organization" }).click();
  await page.getByRole("button", { name: "View Test Bay" }).click();
  await expect(page.getByRole("dialog")).toContainText("Organization ID");
  const downloaded = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Export organization catalog" })
    .click();
  const catalog = JSON.parse(
    await readFile((await (await downloaded).path())!, "utf8"),
  );
  expect(catalog.name).toBe("Forge Site");
  expect(catalog.workspaces).toHaveLength(1);
  expect(catalog.workspaces[0].name).toBe("Test Bay");
  expect(catalog.workspaces[0].enabledAccounts).toBe(1);
  await page.screenshot({
    path: testInfo.outputPath("organization-catalog.png"),
    fullPage: true,
  });
  await writeFile(
    testInfo.outputPath("organization-catalog.url.txt"),
    page.url(),
  );

  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "Rename Forge Site" }).click();
  await page.getByLabel("Organization name").fill("Forge Pilot");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await page
    .getByRole("button", { name: "Add workspace to Forge Pilot" })
    .click();
  await page.getByLabel("Workspace name").fill("Assembly Bay");
  await account(page, "forge-assembly-admin");
  await newPassword(page);
  await page
    .getByRole("button", { name: "Add workspace", exact: true })
    .click();
  await expect(
    page.getByRole("cell", { name: "Forge Pilot", exact: true }),
  ).toHaveCount(2);
  await page.getByLabel("Search", { exact: true }).fill("Assembly Bay");
  await page.getByRole("button", { name: "Apply", exact: true }).click();
  await expect(page.getByRole("cell", { name: "Test Bay" })).toHaveCount(0);
  await expect(
    page.getByRole("cell", { name: "Assembly Bay", exact: true }),
  ).toBeVisible();
  await responsive(page);
  await page.context().clearCookies();
  await signIn(page, "forge-test-admin");
  await expect(
    page.getByRole("link", { name: "Organizations", exact: true }),
  ).toHaveCount(0);
  await expect(
    page.getByRole("link", { name: "Users", exact: true }),
  ).toBeVisible();
  expect(
    (await page.request.get("/api/backend/platform/workspaces")).status(),
  ).toBe(403);
});

test("delegated invitations, one-time acceptance, revocation and last-seat enforcement", async ({
  page,
  browser,
  baseURL,
}) => {
  await signIn(page, "host-admin", process.env.AXONFORGE_E2E_PASSWORD!);
  async function create(path: string, data: Record<string, unknown>) {
    const result = await page.request.post("/api/backend/identity/" + path, {
      headers: { Origin: baseURL! },
      data,
    });
    expect(result.status()).toBe(201);
    return (await result.json()).id;
  }
  await create("roles", { name: viewer, permissions: ["registry.read"] });
  const roleId = await create("roles", {
    name: delegate,
    permissions: ["registry.read", "invitations.manage"],
  });
  await create("users", {
    username: "host-inviter",
    displayName: "Host inviter",
    roleId,
    password,
  });
  await page.getByRole("link", { name: "Invitations", exact: true }).click();
  await expect(page.getByText(/2 of 3 seats used/)).toBeVisible();
  const revoked = await issue(page, "host-cancelled");
  await page.getByRole("button", { name: "Revoke host-cancelled" }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Revoke", exact: true })
    .click();
  await expect(page.getByRole("cell", { name: /^revoked$/i })).toBeVisible();
  const pending = await issue(page, "host-waiting");
  const inviter = await browser.newPage({ baseURL });
  const recipient = await browser.newPage({ baseURL });
  try {
    await signIn(inviter, "host-inviter");
    await expect(
      inviter.getByRole("link", { name: "Users", exact: true }),
    ).toHaveCount(0);
    await inviter
      .getByRole("link", { name: "Invitations", exact: true })
      .click();
    await expect(
      inviter.getByText(/Only invitations you issued/),
    ).toBeVisible();
    const link = await issue(inviter, "host-member");
    await expect(
      inviter.getByRole("cell", { name: "host-waiting" }),
    ).toHaveCount(0);
    await responsive(inviter);

    let exposed = false;
    recipient.on("request", (request) => {
      if (
        [revoked, pending, link].some((value) =>
          request.url().includes(new URL(value).hash.slice(1)),
        )
      )
        exposed = true;
    });
    async function accept(value: string, expected: number) {
      await recipient.goto(value);
      await expect(recipient).toHaveURL(/\/invite$/);
      await newPassword(recipient);
      const response = recipient.waitForResponse((r) =>
        r.url().endsWith("/identity/invitations/accept"),
      );
      await recipient
        .getByRole("button", { name: "Accept invitation" })
        .click();
      expect((await response).status()).toBe(expected);
      if (expected !== 204)
        await expect(
          recipient.getByRole("main").getByRole("alert"),
        ).toBeVisible();
    }
    await accept(revoked, 400);
    await accept(link, 204);
    await expect(recipient.getByRole("status")).toContainText(
      "Invitation accepted",
    );
    await accept(link, 400);
    await accept(pending, 409);
    expect(exposed).toBe(false);
    expect(await recipient.evaluate(() => window.localStorage.length)).toBe(0);
    await signIn(recipient, "host-member");
    await expect(
      recipient.getByRole("link", { name: "Invitations", exact: true }),
    ).toHaveCount(0);
    expect(
      (
        await recipient.request.get("/api/backend/identity/invitations")
      ).status(),
    ).toBe(403);
    await page.reload();
    await expect(page.getByText(/3 of 3 seats used/)).toBeVisible();
    await page
      .getByRole("combobox", { name: "Status", exact: true })
      .selectOption("accepted");
    await page.getByRole("button", { name: "Apply", exact: true }).click();
    await expect(page.getByRole("cell", { name: "host-waiting" })).toHaveCount(
      0,
    );
    await page.getByRole("button", { name: "View host-member" }).click();
    await expect(page.getByRole("dialog")).toContainText(viewer);
  } finally {
    await inviter.close();
    await recipient.close();
  }
});
