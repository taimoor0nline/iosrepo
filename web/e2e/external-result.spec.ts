import { expect, test } from "@playwright/test";
import { readFile } from "node:fs/promises";

test("external inspection manifest imports as draft and exports verified original bytes", async ({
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
    code: "RESULT-E2E",
    name: "Inspection workshop",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "RESULT-E2E",
    name: "Inspection fixture",
    status: "planned",
  });
  const profile = await post("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "Inspection profile",
    manufacturer: "Virtual maker",
    model: "V3",
    documentReference: "DOC",
  });
  const approved = await post("equipment-profiles/" + profile.id + "/approve", {
    version: profile.version,
    approvalReference: "REVIEW",
  });
  const project = await post("engineering/project", {
    profileId: profile.id,
    data: {
      code: "RESULT-E2E",
      name: "Fixture project",
      reference: "DOC",
      detail: "Fixture",
    },
  });
  const bytes = Buffer.from(
    JSON.stringify({
      schemaVersion: 1,
      resultKind: "inspection",
      projectId: project.id,
      profileRevision: approved.version,
      code: "RESULT-E2E",
      name: "Imported inspection",
      externalResultId: "INSPECT-E2E",
      summary: "Reported inspection result",
      outcome: "fail",
      occurredAt: new Date().toISOString(),
    }),
  );
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Validation evidence", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Validation evidence", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("button", { name: "Import result", exact: true })
    .click();
  await page
    .getByLabel("Result manifest (JSON, up to 16 KiB)")
    .setInputFiles({
      name: "result.json",
      mimeType: "application/json",
      buffer: bytes,
    });
  await page.getByRole("button", { name: "Import draft", exact: true }).click();
  const row = page
    .getByRole("row")
    .filter({
      has: page.getByRole("cell", { name: "Imported inspection", exact: true }),
    });
  await expect(
    row.getByRole("cell", { name: "external-perception", exact: true }),
  ).toBeVisible();
  await expect(
    row.getByRole("cell", { name: "draft", exact: true }),
  ).toBeVisible();
  await expect(
    row.getByRole("button", { name: "Edit Imported inspection", exact: true }),
  ).toHaveCount(0);
  await row
    .getByRole("button", { name: "View Imported inspection", exact: true })
    .click();
  await expect(
    page.getByText("Server SHA-256 matches the declared digest.", {
      exact: true,
    }),
  ).toBeVisible();
  const download = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Download verified bytes", exact: true })
    .click();
  const saved = await download;
  expect(saved.suggestedFilename()).toBe("inspection-result.json");
  expect(await readFile((await saved.path())!)).toEqual(bytes);
});
