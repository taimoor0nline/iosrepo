import { expect, test } from "@playwright/test";
import { createHash } from "node:crypto";
import { readFile, writeFile } from "node:fs/promises";

test("validation case register, frozen linked draft and larger verified evidence", async ({
  page,
}, testInfo) => {
  const base =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  async function login(username: string) {
    const res = await page.request.post(base + "identity/login", {
      data: { username, password },
    });
    expect(res.ok(), await res.text()).toBeTruthy();
    return { Authorization: "Bearer " + (await res.json()).token };
  }
  const headers = await login("e2e-admin");
  async function post(route: string, data: unknown, auth = headers) {
    const res = await page.request.post(base + route, { headers: auth, data });
    expect(res.ok(), await res.text()).toBeTruthy();
    return res.json();
  }
  const users = await page.request.get(
    base + "identity/users?search=e2e-admin",
    { headers },
  );
  expect(users.ok()).toBeTruthy();
  const admin = (await users.json()).items.find(
    (x: { username: string }) => x.username === "e2e-admin",
  );
  await post("identity/users", {
    username: "validation-reviewer",
    displayName: "Validation reviewer",
    password,
    roleId: admin.roleId,
  });
  const reviewer = await login("validation-reviewer");
  const site = await post("workspace/sites", {
    code: "VC-E2E",
    name: "Validation workshop",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "VC-E2E",
    name: "Validation fixture",
    status: "planned",
  });
  const profile = await post("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "Validation profile",
    manufacturer: "Fixture maker",
    model: "V1",
    documentReference: "DOC",
  });
  await post("equipment-profiles/" + profile.id + "/approve", {
    version: profile.version,
    approvalReference: "REVIEW",
  });
  const project = await post("engineering/project", {
    profileId: profile.id,
    data: {
      code: "VC-E2E",
      name: "Validation fixture project",
      reference: "PLAN",
      detail: "Fixture",
    },
  });
  const plan = await post("engineering/test-case", {
    projectId: project.id,
    data: {
      code: "VC-E2E",
      name: "Fixture validation case",
      reference: "TEST-PLAN",
      detail: "Expected synthetic result",
      category: "sil",
    },
  });
  await post(
    "engineering/test-case/" + plan.id + "/review",
    { version: plan.version, reviewReference: "INDEPENDENT-REVIEW" },
    reviewer,
  );
  const bytes = Buffer.alloc(65536, 43);
  const result = await post("engineering/validation", {
    projectId: project.id,
    data: {
      code: "VC-E2E",
      name: "Fixture validation result",
      reference: "FIXTURE-RESULT",
      detail: "Reported result",
      category: "sil",
      outcome: "pass",
      evidenceSource: "fixture",
      digest: createHash("sha256").update(bytes).digest("hex"),
      occurredAt: new Date().toISOString(),
    },
  });
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Validation test cases", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Validation test cases", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("cell", { name: "Fixture validation case", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("link", { name: "Validation evidence", exact: true })
    .click();
  const row = page
    .getByRole("row")
    .filter({
      has: page.getByRole("cell", {
        name: "Fixture validation result",
        exact: true,
      }),
    });
  await row
    .getByRole("button", { name: "More actions for Fixture validation result" })
    .click();
  await page
    .getByRole("button", { name: "Link reviewed test case", exact: true })
    .click();
  await page
    .getByLabel("Find reviewed test case", { exact: true })
    .fill("VC-E2E");
  await page
    .getByLabel("Reviewed test case", { exact: true })
    .selectOption(plan.id);
  await expect(page.getByText("TEST-PLAN", { exact: true })).toBeVisible();
  await page
    .getByLabel("Rollback / disposition reference", { exact: true })
    .fill("ROLLBACK-FIXTURE");
  await page
    .getByRole("button", { name: "Link evidence", exact: true })
    .click();
  await expect(
    page.getByRole("status").filter({ hasText: "Test case linked" }),
  ).toBeVisible();
  await expect(
    row.getByRole("button", {
      name: "Edit Fixture validation result",
      exact: true,
    }),
  ).toHaveCount(0);
  await expect(
    row.getByRole("cell", { name: "VC-E2E", exact: true }).last(),
  ).toBeVisible();
  await row
    .getByRole("button", { name: "More actions for Fixture validation result" })
    .click();
  await expect(
    page.getByRole("button", { name: "Review", exact: true }),
  ).toHaveCount(0);
  await page
    .getByRole("button", { name: "Verify and store evidence", exact: true })
    .click();
  await page
    .getByLabel("Evidence file (up to 1 MiB)", { exact: true })
    .setInputFiles({
      name: "fixture.bin",
      mimeType: "application/octet-stream",
      buffer: bytes,
    });
  await page
    .getByRole("button", { name: "Verify and store", exact: true })
    .click();
  await row
    .getByRole("button", {
      name: "View Fixture validation result",
      exact: true,
    })
    .click();
  await expect(
    page.getByText("Server SHA-256 matches the declared digest.", {
      exact: true,
    }),
  ).toBeVisible();
  await expect(
    page.getByText("ROLLBACK-FIXTURE", { exact: true }),
  ).toBeVisible();
  const pending = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Download verified bytes", exact: true })
    .click();
  expect(await readFile((await (await pending).path())!)).toEqual(bytes);
  await page.setViewportSize({ width: 360, height: 800 });
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= window.innerWidth,
    ),
  ).toBeTruthy();
  const current = await page.request.get(
    base + "engineering/validation/" + result.id,
    { headers },
  );
  const version = (await current.json()).version;
  await post(
    "engineering/validation/" + result.id + "/review",
    { version, reviewReference: "INDEPENDENT-REVIEW" },
    reviewer,
  );
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.getByRole("link", { name: "Retrofit projects", exact: true }).click();
  await page.getByRole("button", { name: "View Validation fixture project", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Test-case coverage", exact: true })).toBeVisible();
  const coverage = page.getByRole("row").filter({
    has: page.getByRole("rowheader", { name: "sil", exact: true }),
  });
  await expect(coverage.getByRole("cell")).toHaveText(["0", "0", "0", "1", "0"]);
  await page.getByRole("button", { name: "Collapse navigation", exact: true }).click();
  await expect(page.getByRole("button", { name: "Expand navigation", exact: true })).toBeVisible();
  await expect(page.getByRole("link", { name: "Retrofit projects", exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Expand navigation", exact: true }).click();
  for (const width of [1440, 1024, 768, 360]) {
    await page.setViewportSize({ width, height: 900 });
    await expect(page.getByRole("heading", { name: "Test-case coverage", exact: true })).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBeTruthy();
    await page.screenshot({ path: testInfo.outputPath("qa-pilot-" + width + ".png"), fullPage: true });
    await writeFile(testInfo.outputPath("qa-pilot-" + width + ".url.txt"), page.url());
  }
  const nav = page.getByRole("navigation", { name: "Main navigation" });
  await expect(nav).toBeHidden();
  const open = page.getByRole("button", { name: "Open navigation", exact: true });
  await expect(open).toHaveAttribute("aria-expanded", "false");
  await open.click();
  await expect(nav).toBeVisible();
  await expect(page.getByRole("button", { name: "Close navigation" })).toHaveAttribute("aria-expanded", "true");
  await nav.getByRole("link", { name: "Validation test cases", exact: true }).click();
  await expect(nav).toBeHidden();
  await expect(page.getByRole("heading", { name: "Validation test cases", exact: true })).toBeVisible();
});
