import { expect, test } from "@playwright/test";
import { readFile } from "node:fs/promises";

test("project pilot records, evidence and virtual rehearsal stay scoped", async ({
  page,
}) => {
  const path =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  const login = await page.request.post(path + "identity/login", {
    data: { username: "e2e-admin", password },
  });
  expect(login.ok()).toBeTruthy();
  const headers = { Authorization: "Bearer " + (await login.json()).token };
  async function post(route: string, data: unknown) {
    const response = await page.request.post(path + route, { headers, data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  }
  const site = await post("workspace/sites", {
    code: "PILOT-E2E",
    name: "Pilot workshop",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "PILOT-E2E",
    name: "Pilot fixture",
    status: "planned",
  });
  const profile = await post("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "Pilot profile",
    manufacturer: "Virtual maker",
    model: "V5",
    documentReference: "DOC",
  });
  await post("equipment-profiles/" + profile.id + "/approve", {
    version: profile.version,
    approvalReference: "REVIEW",
  });
  const project = await post("engineering/project", {
    profileId: profile.id,
    data: {
      code: "PILOT-E2E",
      name: "Pilot exercise project",
      reference: "PLAN",
      detail: "Fixture",
      category: "mining",
    },
  });
  await post("engineering/checklist", {
    projectId: project.id,
    data: {
      code: "PILOT-AUTH",
      name: "Fixture authorization",
      reference: "DOC",
      detail: "Not site approved",
      category: "owner-authorization",
      outcome: "blocked",
      occurredAt: new Date().toISOString(),
    },
  });
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Retrofit projects", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Retrofit projects", exact: true }),
  ).toBeVisible();
  const row = page.getByRole("row").filter({
    has: page.getByRole("cell", {
      name: "Pilot exercise project",
      exact: true,
    }),
  });
  await row
    .getByRole("button", { name: "View Pilot exercise project", exact: true })
    .click();
  await expect(
    page.getByRole("heading", {
      name: "Pilot documentation evidence",
      exact: true,
    }),
  ).toBeVisible();
  await expect(
    page.getByRole("rowheader", { name: "owner-authorization", exact: true }),
  ).toBeVisible();
  await expect(
    page.getByText(
      "Documentation status only — physical acceptance is not established by this report.",
      { exact: true },
    ),
  ).toBeVisible();
  await expect(page.getByText("Unregistered", { exact: true })).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Register pilot" }),
  ).toHaveCount(0);
  const exportPending = page.waitForEvent("download");
  await page.getByRole("button", { name: "Export handover package" }).click();
  const exported = await exportPending;
  const pkg = JSON.parse(await readFile((await exported.path())!, "utf-8"));
  expect(pkg.project.id).toBe(project.id);
  expect(pkg.industry).toBe("mining");
  expect(pkg.packageKind).toBe("project-documentation-handover");
  expect(
    pkg.records.some((r: { outcome: string }) => r.outcome === "blocked"),
  ).toBe(true);
  await page.setViewportSize({ width: 360, height: 800 });
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= window.innerWidth,
    ),
  ).toBeTruthy();
  await page.setViewportSize({ width: 1440, height: 900 });
  await page
    .getByRole("button", { name: "Back to register", exact: true })
    .click();
  const more = row.getByRole("button", {
    name: "More actions for Pilot exercise project",
    exact: true,
  });
  await more.click();
  await page.getByRole("button", { name: "Manage pilot", exact: true }).click();
  await expect(page.getByText("Project review required")).toBeVisible();
  await page.getByRole("button", { name: "Register pilot" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByRole("button", { name: "Register pilot" }).click();
  await expect(dialog.getByLabel("Customer reference")).toBeFocused();
  await dialog.getByLabel("Customer reference").fill("CUSTOMER-01");
  await dialog.getByLabel("Support reference").fill("SUPPORT-01");
  await dialog.getByLabel("Record reference").fill("ONBOARD-01");
  await dialog.getByRole("button", { name: "Register pilot" }).click();
  await expect(dialog).toHaveCount(0);
  await expect(page.getByText("Onboarding", { exact: true })).toBeVisible();
  await expect(page.getByText("CUSTOMER-01", { exact: true })).toBeVisible();
  await expect(page.getByText("SUPPORT-01", { exact: true })).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Register pilot" }),
  ).toHaveCount(0);
  await expect(
    page.getByRole("button", { name: "Approve documentation" }),
  ).toHaveCount(0);
  await page.getByText("Recent pilot activity").click();
  await expect(page.getByText("ONBOARD-01", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "العربية" }).click();
  await expect(
    page.getByRole("heading", { name: "توثيق المشروع التجريبي" }),
  ).toBeVisible();
  await expect(page.getByText("يلزم مراجعة المشروع")).toBeVisible();
  for (const width of [360, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 800 });
    expect(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    ).toBeTruthy();
  }
  await expect(page.getByRole("button", { name: "تسجيل النشر" })).toHaveCount(
    0,
  );
  await post("engineering/project/" + project.id + "/review", {
    version: project.version,
    reviewReference: "PROJECT-REVIEW",
  });
  await page.getByRole("button", { name: "تحديث" }).click();
  await expect(page.getByText(/project: reviewed\./)).toBeVisible();
  await page.getByRole("button", { name: "تسجيل النشر" }).click();
  await expect(dialog.getByRole("button", { name: "إلغاء" })).toBeVisible();
  await dialog.getByLabel("مرجع السجل").fill("DEPLOY-01");
  await dialog.getByRole("button", { name: "تسجيل النشر" }).click();
  await expect(dialog).toHaveCount(0);
  await page.getByRole("button", { name: "English" }).click();
  await expect(
    page.getByText("Deployment recorded", { exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Submit for review" }),
  ).toHaveCount(0);
  for (const [action, reference, status] of [
    ["Open support case", "CASE-01", "Support case open"],
    ["Record resolution", "RESOLUTION-01", "Deployment recorded"],
  ]) {
    await page.getByRole("button", { name: action }).click();
    await expect(dialog.getByLabel("Customer reference")).toHaveCount(0);
    await dialog.getByLabel("Record reference").fill(reference);
    await dialog.getByRole("button", { name: action }).click();
    await expect(dialog).toHaveCount(0);
    await expect(page.getByText(status, { exact: true })).toBeVisible();
  }
  await page.getByRole("button", { name: "Back to register" }).click();
  await more.click();
  await page
    .getByRole("button", { name: "Run virtual rehearsal", exact: true })
    .click();
  await page
    .getByLabel("Evidence code", { exact: true })
    .fill("PILOT-REHEARSAL");
  await page
    .getByLabel("Evidence name", { exact: true })
    .fill("Link loss exercise");
  await page.getByLabel("Scenario", { exact: true }).selectOption("link-loss");
  await page
    .getByRole("button", { name: "Run and store draft", exact: true })
    .click();
  await expect(
    page.getByText("Fixture passed — draft evidence recorded", { exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("cell", { name: "rejected-fault", exact: true }).first(),
  ).toBeVisible();
  await page
    .getByRole("link", { name: "Open validation evidence", exact: true })
    .click();
  const evidence = page.getByRole("row").filter({
    has: page.getByRole("cell", { name: "Link loss exercise", exact: true }),
  });
  await expect(
    evidence.getByRole("cell", { name: "fixture", exact: true }),
  ).toBeVisible();
  await expect(
    evidence.getByRole("cell", { name: "draft", exact: true }),
  ).toBeVisible();
  await expect(
    evidence.getByRole("button", {
      name: "Edit Link loss exercise",
      exact: true,
    }),
  ).toHaveCount(0);
  await evidence
    .getByRole("button", { name: "View Link loss exercise", exact: true })
    .click();
  const download = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Download verified bytes", exact: true })
    .click();
  const saved = await download;
  expect(saved.suggestedFilename()).toBe("virtual-authority-rehearsal.json");
  const manifest = JSON.parse(await readFile((await saved.path())!, "utf-8"));
  expect(manifest.projectId).toBe(project.id);
  expect(manifest.evidenceSource).toBe("fixture");
  expect(manifest.result.passed).toBe(true);
});
