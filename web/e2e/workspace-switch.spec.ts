import { test, expect } from "@playwright/test";

test.skip(
  process.env.AXONFORGE_E2E_PLATFORM !== "1",
  "Requires platform fixture",
);
test.use({ trace: "off", screenshot: "off", video: "off" });

test("verified links rotate the browser session and reset both tabs to the new scope", async ({
  page,
  context,
  request,
}) => {
  const password = "Fixture only linked member password 73";
  const homePassword = process.env.AXONFORGE_E2E_PASSWORD!;
  const username = "switch-operator";
  const workspaces = page.getByRole("button", {
    name: "Workspaces",
    exact: true,
  });
  const dialog = page.getByRole("dialog");
  const session = async () =>
    (await context.cookies()).find((c) => c.name === "axonforge_session");
  await page.goto("/login");
  await page.getByLabel("Username").fill("host-admin");
  await page.getByLabel("Password", { exact: true }).fill(homePassword);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(workspaces).toContainText("Operations");
  const origin = new URL(page.url()).origin;
  const home = await session();
  expect(home?.httpOnly).toBe(true);
  const result = await page.request.post(
    "/api/backend/platform/organizations",
    {
      headers: { Origin: origin },
      data: {
        organizationName: "Industrial Services",
        workspaceName: "Machine Shop",
        username,
        displayName: "Workshop Manager",
        password,
      },
    },
  );
  expect(result.status()).toBe(201);
  const destination = await result.json();

  const other = await context.newPage();
  await other.goto("/organizations");
  await expect(
    other.getByRole("button", { name: "Workspaces", exact: true }),
  ).toContainText("Operations");

  await workspaces.click();
  await expect(dialog).not.toContainText("Machine Shop");
  await dialog.getByRole("button", { name: "Link workspace" }).click();
  await dialog.getByLabel("Current password").fill(homePassword);
  await dialog.getByLabel("Other workspace username").fill(username);
  await dialog.getByLabel("Other workspace password").fill("Wrong credentials");
  await dialog.getByRole("button", { name: "Link workspace" }).click();
  await expect(dialog.getByRole("alert")).toBeVisible();
  await dialog.getByLabel("Other workspace password").fill(password);
  await dialog.getByRole("button", { name: "Link workspace" }).click();
  await expect(dialog).toContainText("Machine Shop");
  for (const width of [360, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    await expect
      .poll(() => page.evaluate(() => document.documentElement.scrollWidth))
      .toBeLessThanOrEqual(width);
    await expect
      .poll(() => dialog.evaluate((d) => d.scrollWidth <= d.clientWidth))
      .toBe(true);
  }
  async function switchTo(name: string) {
    await dialog.getByRole("button", { name: "Switch to " + name }).click();
    // Read the real gateway body before navigation discards it in Chromium.
    let fields: string[] = [];
    await page.route(
      "**/identity/workspaces/switch",
      async (route) => {
        const live = await route.fetch({ maxRedirects: 0 });
        fields = Object.keys(await live.json());
        await route.fulfill({ response: live });
      },
      { times: 1 },
    );
    const exchanging = page.waitForResponse((r) =>
      r.url().endsWith("/identity/workspaces/switch"),
    );
    await dialog.getByRole("button", { name: "Switch", exact: true }).click();
    const response = await exchanging;
    expect(response.status()).toBe(200);
    expect(fields).toEqual(["title"]);
    expect(response.headers()["cache-control"]).toContain("no-store");
    await expect(workspaces).toContainText(name);
    await expect(
      other.getByRole("button", { name: "Workspaces", exact: true }),
    ).toContainText(name);
    await expect(other).toHaveURL(/\/profile$/);
  }
  await switchTo("Machine Shop");
  const linked = await session();
  expect(linked?.httpOnly && linked.value !== home?.value).toBe(true);
  const old = await request.get("/api/backend/identity/me", {
    headers: { Cookie: "axonforge_session=" + home!.value },
  });
  expect(old.status()).toBe(401);
  const me = await (await page.request.get("/api/backend/identity/me")).json();
  expect(me.workspaceId).toBe(destination.workspaceId);
  expect(me.organizationId).toBe(destination.organizationId);
  await expect(
    page.getByRole("link", { name: "Organizations", exact: true }),
  ).toHaveCount(0);
  expect(
    (await page.request.get("/api/backend/platform/workspaces")).status(),
  ).toBe(403);
  await workspaces.click();
  await expect(
    dialog.getByRole("button", { name: "Link workspace" }),
  ).toHaveCount(0);
  await switchTo("Operations");
  await expect(
    page.getByRole("link", { name: "Organizations", exact: true }),
  ).toBeVisible();
  await workspaces.click();
  await dialog.getByRole("button", { name: "Unlink Machine Shop" }).click();
  await dialog.getByRole("button", { name: "Unlink", exact: true }).click();
  await expect(dialog).toContainText("Link workspace");
  await expect(dialog).not.toContainText("Machine Shop");
});
