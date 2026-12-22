import { expect, test, type Page } from "@playwright/test";
import { readFile, writeFile } from "node:fs/promises";
import { createHash } from "node:crypto";

test("vision selection requires independent review with activation, rollback and revocation", async ({
  page,
  browser,
  baseURL,
}, testInfo) => {
  const base =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  const auth = await page.request.post(base + "identity/login", {
    data: { username: "e2e-admin", password },
  });
  expect(auth.ok()).toBeTruthy();
  const headers = { Authorization: "Bearer " + (await auth.json()).token };
  async function post(endpoint: string, data: unknown) {
    const response = await page.request.post(base + endpoint, {
      headers,
      data,
    });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  }
  const users = await page.request.get(
    base + "identity/users?search=e2e-admin",
    { headers },
  );
  const admin = (await users.json()).items.find(
    (x: { username: string }) => x.username === "e2e-admin",
  );
  await post("identity/users", {
    username: "vision-web-reviewer",
    displayName: "Vision Reviewer",
    password,
    roleId: admin.roleId,
  });
  const site = await post("workspace/sites", {
    code: "VISION-E2E",
    name: "Vision fixture",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "VISION-E2E",
    name: "Vision fixture",
    status: "planned",
  });
  const profile = await post("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "Vision profile",
    manufacturer: "Fixture",
    model: "Fixture",
    documentReference: "DOC",
  });
  const approved = await post("equipment-profiles/" + profile.id + "/approve", {
    version: profile.version,
    approvalReference: "REVIEW",
  });
  const project = await post("engineering/project", {
    profileId: profile.id,
    data: {
      code: "VISION-E2E",
      name: "Vision project",
      reference: "DOC",
      detail: "Fixture",
    },
  });
  const digest = "a".repeat(64);
  function manifest(revision: number) {
    return (
      JSON.stringify({
        schemaVersion: 1,
        revision,
        releaseReference: "VISION-" + revision,
        approvalReference: "offline-review",
        validUntil: new Date(Date.now() + 86400000).toISOString(),
        inputSha256: {
          config: digest,
          plan: digest,
          labels: digest,
          reports: digest,
        },
        cameraConfigSha256: null,
        projectId: project.id,
        profileRevision: approved.version,
        providerId: "fixture-vendor",
        modelId: "fixture-model",
        modelVersion: String(revision),
        cameraId: "fixture-camera",
        consentReference: "consent",
        modelSha256: digest,
        sourceKind: "held-out",
        selectedAt: new Date(Date.now() - 60000).toISOString(),
        datasetReference: "dataset",
        labelReviewReference: "label-review",
        minimums: {
          minSamplesPerClass: 10,
          minAccuracyBps: 8000,
          minCoverageBps: 9000,
          minPassRecallBps: 8000,
          minFailRecallBps: 8000,
        },
      }) + "\n"
    );
  }
  async function login(p: Page, username: string) {
    await p.goto("/login");
    await p.getByLabel("Username").fill(username);
    await p.getByLabel("Password", { exact: true }).fill(password);
    await p.getByRole("button", { name: "Sign in", exact: true }).click();
    await p.getByRole("link", { name: "Vision releases", exact: true }).click();
    await expect(
      p.getByRole("heading", { name: "Vision releases", exact: true }),
    ).toBeVisible();
  }
  async function action(p: Page, name: string, status: string) {
    await p.getByRole("button", { name, exact: true }).click();
    await p.getByLabel("Decision reference").fill("VISION-DECISION");
    await p.getByRole("button", { name: "Confirm", exact: true }).click();
    await expect(p.getByText(status, { exact: true })).toBeVisible();
  }
  async function open(p: Page, revision: number) {
    await p
      .getByRole("button", { name: "View VISION-" + revision, exact: true })
      .click();
    await expect(
      p.getByRole("heading", { name: "VISION-" + revision, exact: true }),
    ).toBeVisible();
  }
  async function create(revision: number) {
    await page.getByRole("button", { name: "Create", exact: true }).click();
    await page
      .getByLabel("Qualified selection JSON file")
      .setInputFiles({
        name: "selection.json",
        mimeType: "application/json",
        buffer: Buffer.from(manifest(revision)),
      });
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(
      page.getByRole("heading", { name: "VISION-" + revision, exact: true }),
    ).toBeVisible();
    await action(page, "Submit for review", "submitted");
    await expect(
      page.getByRole("button", { name: "Approve", exact: true }),
    ).toHaveCount(0);
  }

  await login(page, "e2e-admin");
  const reviewer = await browser.newPage({ baseURL });
  try {
    await login(reviewer, "vision-web-reviewer");
    await create(1);
    for (const width of [360, 768, 1440]) {
      await page.setViewportSize({ width, height: 900 });
      expect(
        await page.evaluate(
          () => document.documentElement.scrollWidth <= window.innerWidth,
        ),
      ).toBeTruthy();
    }
    await reviewer.reload();
    await open(reviewer, 1);
    await action(reviewer, "Approve", "approved");
    await page.getByRole("button", { name: "Back", exact: true }).click();
    await open(page, 1);
    await action(page, "Activate", "active");
    const download = page.waitForEvent("download");
    await page
      .getByRole("button", { name: "Download active selection", exact: true })
      .click();
    const data = await readFile((await (await download).path())!);
    const hash = createHash("sha256").update(data).digest("hex");
    await expect(page.getByText(hash, { exact: true })).toBeVisible();
    await page.screenshot({
      path: testInfo.outputPath("vision-release-active.png"),
      fullPage: true,
    });
    await writeFile(
      testInfo.outputPath("vision-release-active.url.txt"),
      page.url(),
    );
    await page.getByRole("button", { name: "Back", exact: true }).click();
    await create(2);
    await reviewer.getByRole("button", { name: "Back", exact: true }).click();
    await open(reviewer, 2);
    await action(reviewer, "Approve", "approved");
    await page.getByRole("button", { name: "Back", exact: true }).click();
    await open(page, 2);
    await action(page, "Activate", "active");
    await page.getByRole("button", { name: "Back", exact: true }).click();
    await open(page, 1);
    await expect(page.getByText("superseded", { exact: true })).toBeVisible();
    await action(page, "Roll back to release", "active");
    await action(page, "Revoke", "revoked");
    await expect(
      page.getByRole("button", {
        name: "Download active selection",
        exact: true,
      }),
    ).toHaveCount(0);
  } finally {
    await reviewer.close();
  }
});
