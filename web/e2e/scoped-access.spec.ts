import { expect, test, type Page } from "@playwright/test";

async function signIn(page: Page, username: string, password: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "Profile", exact: true }),
  ).toBeVisible();
}

test("an internal reader sees only selected site assets, and an empty grant revokes access", async ({
  page,
  browser,
  baseURL,
}) => {
  await signIn(
    page,
    "e2e-admin",
    process.env.AXONFORGE_E2E_PASSWORD ||
      "Fixture only administrator password 42",
  );
  const headers = { Origin: new URL(page.url()).origin };
  async function create(resource: string, data: Record<string, unknown>) {
    const response = await page.request.post("/api/backend/" + resource, {
      headers,
      data,
    });
    expect(response.status()).toBe(201);
    return (await response.json()).id as string;
  }
  const password = "Scoped reader fixture password 84";
  const roleId = await create("identity/roles", {
    name: "INT29 Inspector",
    permissions: ["registry.read"],
  });
  const userId = await create("identity/users", {
    username: "int29-inspector",
    displayName: "INT29 Inspector",
    roleId,
    password,
  });
  const siteId = await create("workspace/sites", {
    code: "INT29",
    name: "Inspector lab",
  });
  const hidden = await create("assets", {
    siteId,
    code: "INT29-A",
    name: "Hidden motor",
    status: "planned",
  });
  const allowed = await create("assets", {
    siteId,
    code: "INT29-B",
    name: "Allowed motor",
    status: "planned",
  });

  const button = (name: string) =>
    page.getByRole("button", { name, exact: true });
  const cell = (name: string) => page.getByRole("cell", { name, exact: true });
  await page
    .getByRole("link", { name: "Restricted accounts", exact: true })
    .click();
  await button("Create").click();
  await page.getByLabel("Account type", { exact: true }).selectOption("staff");
  await page.getByLabel("Find user", { exact: true }).fill("int29-inspector");
  await page.getByLabel("User", { exact: true }).selectOption(userId);
  await button("Save").click();
  await expect(cell("Internal staff")).toBeVisible();

  await page
    .getByRole("link", { name: "Site and asset grants", exact: true })
    .click();
  await button("Create").click();
  await page
    .getByLabel("Restricted account", { exact: true })
    .selectOption({
      label: "INT29 Inspector (int29-inspector) — Internal staff",
    });
  await page.getByLabel("Site", { exact: true }).selectOption(siteId);
  await expect(page.getByLabel("Asset access", { exact: true })).toHaveValue(
    "selected",
  );
  await page.getByRole("checkbox", { name: "Allowed motor (INT29-B)" }).check();
  await expect(
    page.getByRole("checkbox", { name: "Hidden motor (INT29-A)" }),
  ).not.toBeChecked();
  await button("Save").click();
  await expect(cell("1 selected asset")).toBeVisible();

  const reader = await browser.newPage({ baseURL });
  try {
    await signIn(reader, "int29-inspector", password);
    await reader.getByRole("link", { name: "Assets", exact: true }).click();
    await expect(
      reader.getByRole("cell", { name: "Allowed motor", exact: true }),
    ).toBeVisible();
    await expect(reader.getByText("Hidden motor")).toHaveCount(0);
    await expect(
      reader.getByRole("button", { name: "Create", exact: true }),
    ).toHaveCount(0);
    expect(
      (await reader.request.get("/api/backend/assets/" + hidden)).status(),
    ).toBe(404);
    expect(
      (await reader.request.get("/api/backend/assets/" + allowed)).status(),
    ).toBe(200);
    expect(
      (
        await reader.request.get(
          "/api/backend/workspace/site-assets?siteId=" + siteId,
        )
      ).status(),
    ).toBe(403);
    await button("Edit Inspector lab").click();
    await page
      .getByRole("checkbox", { name: "Allowed motor (INT29-B)" })
      .uncheck();
    await expect(
      page.getByText(/Saving this grant blocks all assets/),
    ).toBeVisible();
    await button("Save").click();
    await expect(cell("No assets")).toBeVisible();
    await reader.getByRole("button", { name: "Refresh table" }).click();
    await expect(reader.getByText("Allowed motor")).toHaveCount(0);
    expect(
      (await reader.request.get("/api/backend/assets/" + allowed)).status(),
    ).toBe(404);
  } finally {
    await reader.close();
  }
});
