import { expect, test } from "@playwright/test";
import { createHash } from "node:crypto";

test("reviewed URDF calibration and checklist reuse record only target drafts", async ({
  page,
}) => {
  const base =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  const login = await page.request.post(base + "identity/login", {
    data: { username: "e2e-admin", password },
  });
  expect(login.ok()).toBeTruthy();
  const headers = { Authorization: "Bearer " + (await login.json()).token };
  async function post(route: string, data: unknown) {
    const response = await page.request.post(base + route, { headers, data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  }
  const site = await post("workspace/sites", {
    code: "ENG-E2E",
    name: "Engineering workshop",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "ENG-E2E",
    name: "Engineering fixture",
    status: "planned",
  });
  const profile = await post("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "Fixture profile",
    manufacturer: "Fixture maker",
    model: "Cal-1",
    documentReference: "DOC",
  });
  await post("equipment-profiles/" + profile.id + "/approve", {
    version: profile.version,
    approvalReference: "REVIEW",
  });
  async function project(code: string, name: string) {
    return post("engineering/project", {
      profileId: profile.id,
      data: {
        code,
        name,
        reference: "PLAN",
        detail: "Fixture",
        category: "manufacturing",
      },
    });
  }
  const target = await project("ENG-TARGET", "Engineering target");
  const source = await project("ENG-SOURCE", "Engineering source");
  const checklist = await post("engineering/checklist", {
    projectId: source.id,
    data: {
      code: "ENG-CHK",
      name: "Source inspection evidence",
      reference: "SOURCE",
      detail: "Fixture",
      category: "inspection",
      outcome: "pass",
      occurredAt: new Date().toISOString(),
    },
  });
  await post("engineering/checklist/" + checklist.id + "/review", {
    version: checklist.version,
    reviewReference: "REVIEW",
  });
  await post("engineering/project/" + source.id + "/review", {
    version: source.version,
    reviewReference: "REVIEW",
  });
  const bytes = Buffer.from(
    "<robot name='arm'><link name='base'/><link name='arm'/><joint name='j' type='revolute'><parent link='base'/><child link='arm'/><limit lower='-1' upper='1' effort='2' velocity='3'/></joint></robot>",
  );
  const model = await post("engineering/robot-model", {
    projectId: target.id,
    data: {
      code: "ENG-ARM",
      name: "Calibration arm",
      reference: "URDF",
      detail: "Fixture",
      category: "arm",
      digest: createHash("sha256").update(bytes).digest("hex"),
    },
  });
  const attached = await post("robot-models/" + model.id + "/structure", {
    version: model.version,
    base64: bytes.toString("base64"),
  });
  await post("engineering/robot-model/" + model.id + "/review", {
    version: attached.version,
    reviewReference: "REVIEW",
  });
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Retrofit projects", exact: true })
    .click();
  await page
    .getByRole("button", {
      name: "More actions for Engineering target",
      exact: true,
    })
    .click();
  await page
    .getByRole("button", { name: "Reuse checklist requirements", exact: true })
    .click();
  await page
    .getByLabel("Find reviewed source project", { exact: true })
    .fill("ENG-SOURCE");
  await page
    .getByLabel("Reviewed source project", { exact: true })
    .selectOption(source.id);
  await page
    .getByLabel("New line code prefix", { exact: true })
    .fill("ENG-COPY");
  await page
    .getByLabel("Compatibility review reference", { exact: true })
    .fill("TARGET-REVIEW");
  await page
    .getByRole("button", {
      name: "Create blocked draft requirements",
      exact: true,
    })
    .click();
  await expect(
    page.getByText(
      "1 blocked draft requirements created; see Inspection & commissioning records.",
      { exact: true },
    ),
  ).toBeVisible();
  await page.goto("/robot-models");
  await page
    .getByRole("button", {
      name: "More actions for Calibration arm",
      exact: true,
    })
    .click();
  await page
    .getByRole("button", { name: "Record joint calibration", exact: true })
    .click();
  await page.getByLabel("Evidence code", { exact: true }).fill("ENG-CAL");
  await page
    .getByLabel("Evidence name", { exact: true })
    .fill("Calibration comparison");
  await page.getByLabel("Moving joint", { exact: true }).selectOption("j");
  await page.getByLabel("Expected (rad)", { exact: true }).fill("0.1");
  await page.getByLabel("Observed (rad)", { exact: true }).fill("0.12");
  await page
    .getByLabel("Documented tolerance (rad)", { exact: true })
    .fill("0.03");
  await page
    .getByLabel("Evidence and tolerance reference", { exact: true })
    .fill("LAB-FIXTURE");
  await page
    .getByLabel("Observation date and time", { exact: true })
    .fill(new Date().toISOString().slice(0, 16));
  await page
    .getByRole("button", { name: "Record draft evidence", exact: true })
    .click();
  await expect(
    page.getByText(
      "Draft joint calibration pass recorded; see Validation evidence.",
      { exact: true },
    ),
  ).toBeVisible();
});
