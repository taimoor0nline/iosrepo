import { test, expect } from "@playwright/test";

const adminPassword =
  process.env.AXONFORGE_E2E_PASSWORD ||
  "Fixture only administrator password 42";
const userPassword = "Fixture only user password 42";
const origin = "http://127.0.0.1:3200";
test("connected administration workflows, grid filters, authorization and responsive navigation", async ({
  page,
  context,
}) => {
  await page.goto("/users");
  await expect(page).toHaveURL(/\/login$/);
  await page.getByRole("link", { name: "Forgot password" }).click();
  await expect(page).toHaveURL(/\/forgot$/);
  await expect(
    page.getByRole("heading", { name: "Forgot password" }),
  ).toBeVisible();
  await expect(page.getByLabel("Password", { exact: true })).toHaveCount(0);
  await expect(
    page.getByRole("link", { name: "Users", exact: true }),
  ).toHaveCount(0);
  await page.getByLabel("Username").fill("fixture-unknown-account");
  await page.getByRole("button", { name: "Request recovery code" }).click();
  await expect(page.getByRole("status")).toContainText(
    "If email recovery is available",
  );
  await page.getByRole("link", { name: "Return to sign in" }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(
    page.getByRole("heading", { name: "Sign in", exact: true }),
  ).toBeVisible();
  await expect(page.getByLabel("Password", { exact: true })).toBeVisible();
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password", { exact: true }).fill(adminPassword);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "Profile", exact: true }),
  ).toBeVisible();
  const cookies = await context.cookies();
  const session = cookies.find((x) => x.name === "axonforge_session");
  expect(session?.httpOnly).toBeTruthy();
  expect(session?.sameSite).toBe("Strict");
  expect(await page.evaluate(() => localStorage.length)).toBe(0);

  await page.getByRole("link", { name: "Roles", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Roles", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page.getByLabel("Role name").fill("Fixture Viewer");
  await page.getByLabel("registry.read").check();
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Fixture Viewer", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "View Fixture Viewer" }).click();
  await expect(page.getByRole("dialog")).toContainText("Created by");
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(
    page.getByRole("button", { name: "View Fixture Viewer" }),
  ).toBeFocused();
  await page.getByRole("button", { name: "Edit Fixture Viewer" }).click();
  await page.getByLabel("Role name").fill("Fixture Reader");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Fixture Reader", exact: true }),
  ).toBeVisible();
  const roleResult = await page.request.get(
    "/api/backend/identity/roles?search=Fixture%20Reader",
  );
  const roleId = (await roleResult.json()).items[0].id;

  await page.getByRole("link", { name: "Users", exact: true }).click();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page
    .getByRole("dialog")
    .getByLabel("Username", { exact: true })
    .fill("fixture-user");
  await page
    .getByRole("dialog")
    .getByLabel("Display name", { exact: true })
    .fill("Fixture User");
  await page
    .getByLabel("Initial password (at least 15 characters)")
    .fill(userPassword);
  await page
    .getByRole("combobox", { name: "Role", exact: true })
    .selectOption(roleId);
  await expect(
    page.getByRole("combobox", { name: "Role", exact: true }),
  ).toHaveValue(roleId);
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "fixture-user", exact: true }),
  ).toBeVisible();
  // Seed enough real users through the authenticated API to exercise paging beyond the first page.
  for (let i = 0; i < 11; i++) {
    const res = await page.request.post("/api/backend/identity/users", {
      headers: { Origin: origin },
      data: {
        username: "fixture-" + String(i).padStart(2, "0"),
        displayName: "Fixture " + i,
        password: userPassword,
        roleId,
      },
    });
    expect(res.status()).toBe(201);
  }
  await page.getByRole("button", { name: "Refresh table" }).click();
  await page.getByLabel("Rows", { exact: true }).selectOption("10");
  await expect(page.getByText("Page 1 of 2")).toBeVisible();
  await page.getByRole("button", { name: "Next page" }).click();
  await expect(page.getByText("Page 2 of 2")).toBeVisible();
  await page.getByRole("button", { name: "Username", exact: true }).click();
  await expect(page.getByText("Page 1 of 2")).toBeVisible();
  await page.getByLabel("Search", { exact: true }).fill("fixture-user");
  await page.getByRole("button", { name: "Apply", exact: true }).click();
  await expect(page.getByText("1 of 13 records")).toBeVisible();
  await page.getByRole("button", { name: /Filters/ }).click();
  // Match the grid's calendar day, including when the browser and UTC dates differ.
  const fixture = await page.request.get(
    "/api/backend/identity/users?search=fixture-user",
  );
  const createdDay = await page.evaluate(
    (timestamp: string) => {
      const date = new Date(timestamp);
      const pad = (n: number) => String(n).padStart(2, "0");
      return [
        date.getFullYear(),
        pad(date.getMonth() + 1),
        pad(date.getDate()),
      ].join("-");
    },
    (await fixture.json()).items[0].createdAt,
  );
  await page.getByLabel("Created from").fill(createdDay);
  await page.getByLabel("Created to").fill(createdDay);
  await page.getByLabel("Search created by").fill("E2E");
  const administrator = await (
    await page.request.get("/api/backend/identity/me")
  ).json();
  const creator = page.getByRole("combobox", {
    name: "Created by",
    exact: true,
  });
  await creator.selectOption(administrator.actorId);
  await expect(creator).toHaveValue(administrator.actorId);
  const filtered = page.waitForResponse((response) => {
    const url = new URL(response.url());
    return (
      url.pathname === "/api/backend/identity/users" &&
      url.searchParams.has("createdFrom") &&
      url.searchParams.get("createdBy") === administrator.actorId
    );
  });
  await page.getByRole("button", { name: "Apply", exact: true }).click();
  expect((await filtered).status()).toBe(200);
  await expect(page.getByText("1 of 13 records")).toBeVisible();
  await page.getByRole("button", { name: "Edit Fixture User" }).click();
  await page
    .getByLabel("Display name", { exact: true })
    .fill("Fixture User Updated");
  const update = page.waitForResponse(
    (response) =>
      response.request().method() === "PUT" &&
      /^\/api\/backend\/identity\/users\/[^/]+$/.test(
        new URL(response.url()).pathname,
      ),
  );
  await page.getByRole("button", { name: "Save", exact: true }).click();
  expect((await update).status()).toBe(200);
  await expect(
    page.getByRole("cell", { name: "Fixture User Updated", exact: true }),
  ).toBeVisible();
  await page.getByLabel("More actions for Fixture User Updated").click();
  await page.getByRole("button", { name: "Verified email" }).click();
  await page
    .getByLabel("Email address (clear to remove)")
    .fill("fixture@example.invalid");
  await page.getByLabel(/I verified this recipient/).check();
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page
    .getByRole("link", { name: "Service accounts", exact: true })
    .click();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await page
    .getByRole("dialog")
    .getByLabel("Username", { exact: true })
    .fill("fixture-service");
  await page
    .getByLabel("Display name", { exact: true })
    .fill("Fixture Service");
  await page
    .getByRole("combobox", { name: "Role", exact: true })
    .selectOption(roleId);
  await expect(
    page.getByRole("combobox", { name: "Role", exact: true }),
  ).toHaveValue(roleId);
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    page.getByRole("dialog", { name: "One-time credential" }),
  ).toBeVisible();
  await expect(page.getByLabel("Credential", { exact: true })).not.toHaveValue(
    "",
  );
  await page.getByRole("button", { name: "Done", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "fixture-service", exact: true }),
  ).toBeVisible();
  await page.getByLabel("More actions for Fixture Service").click();
  await page.getByRole("button", { name: "Rotate credential" }).click();
  await page.getByRole("button", { name: "Confirm", exact: true }).click();
  await expect(
    page.getByRole("dialog", { name: "One-time credential" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Done", exact: true }).click();
  await page.getByRole("button", { name: "Disable Fixture Service" }).click();
  await page.getByRole("button", { name: "Confirm", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Disabled", exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Email", exact: true }).click();
  await expect(page.getByText("SMTP configuration")).toBeVisible();
  await expect(page.getByText("Disabled", { exact: true })).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Delivery history" }),
  ).toBeVisible();

  await page.goto("/telemetry-retention");
  await expect(
    page.getByRole("heading", { name: "Telemetry capacity review" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Calculate", exact: true }).click();
  await expect(
    page.getByText("Configured peak samples/day", { exact: true }),
  ).toBeVisible();
  await expect(
    page.getByText("Measured-source records received (last 24 h)", {
      exact: true,
    }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Users", exact: true }).click();
  for (const width of [360, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 850 });
    await expect(
      page.getByRole("heading", { name: "Users", exact: true }),
    ).toBeVisible();
    expect(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    ).toBe(true);
  }
  await page.getByLabel("Search", { exact: true }).fill("fixture-00");
  await page.getByRole("button", { name: "Apply", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "fixture-00", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Delete Fixture 0" }).click();
  await page.getByRole("button", { name: "Confirm", exact: true }).click();
  await expect(page.getByText("0 of 12 records")).toBeVisible();
  // BFF origin check, and then viewer denial to both direct API and UI.
  expect(
    (
      await page.request.post("/api/backend/identity/roles", {
        headers: { Origin: "https://untrusted.invalid" },
        data: { name: "Forbidden", permissions: [] },
      })
    ).status(),
  ).toBe(403);
  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(page).toHaveURL(/\/login$/);
  await page.getByLabel("Username").fill("fixture-user");
  await page.getByLabel("Password", { exact: true }).fill(userPassword);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "Profile", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("link", { name: "Users", exact: true }),
  ).toHaveCount(0);
  expect((await page.request.get("/api/backend/identity/users")).status()).toBe(
    403,
  );
  await page.goto("/users");
  await expect(page.getByRole("main").getByRole("alert")).toContainText(
    "Access denied",
  );
  await page.getByRole("link", { name: "Assets", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Assets", exact: true }),
  ).toBeVisible();
  await page.getByRole("link", { name: "Sessions", exact: true }).click();
  await expect(
    page.getByRole("cell", { name: "Current", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Revoke current session" }).click();
  await page.getByRole("button", { name: "Revoke", exact: true }).click();
  await expect(page).toHaveURL(/\/login$/);
});
