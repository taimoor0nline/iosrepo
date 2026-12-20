import { expect, test } from "@playwright/test";
import { readFile } from "node:fs/promises";

test("recording download uses real fixture telemetry and preserves provenance", async ({
  page,
}) => {
  const origin = process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080";
  const path = origin + "/api/v1/";
  const password =
    process.env.AXONFORGE_E2E_PASSWORD ||
    "Fixture only administrator password 42";
  const request = page.request;
  const login = await request.post(path + "identity/login", {
    data: { username: "e2e-admin", password },
  });
  expect(login.ok()).toBeTruthy();
  const token = (await login.json()).token;
  async function post(
    route: string,
    data: unknown,
    scheme = "Bearer",
    credential = token,
  ) {
    const response = await request.post(path + route, {
      data,
      headers: { Authorization: scheme + " " + credential },
    });
    expect(response.ok()).toBeTruthy();
    return response.json();
  }
  const site = await post("workspace/sites", {
    code: "REC-E2E",
    name: "Recording fixture",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "REC-MOTOR",
    name: "Recording fixture motor",
    status: "planned",
  });
  const gateway = await post("edge-management", {
    siteId: site.id,
    code: "REC-GW",
    name: "Recording fixture gateway",
  });
  const channel = await post("channels", {
    assetId: asset.id,
    gatewayId: gateway.id,
    code: "REC-TEMP",
    name: "Recording fixture temperature",
    protocol: "mqtt",
    sourceRef: "fixture.recording.temperature",
    unit: "Cel",
    sourceKind: "fixture",
    minIntervalSeconds: 5,
  });
  const approved = await post("channels/" + channel.id + "/approve", {
    version: channel.version,
    approvalReference: "E2E-VIRTUAL",
  });
  const enrolled = await post(
    "edge/enroll",
    undefined,
    "EdgeEnrollment",
    gateway.enrollmentCode,
  );
  const observedAt = new Date(Date.now() - 60_000).toISOString();
  await post(
    "edge/observations",
    {
      samples: [
        {
          channelId: channel.id,
          approvedRevision: approved.version,
          sequence: 1,
          observedAt,
          value: 22.75,
          quality: "good",
        },
        {
          channelId: channel.id,
          approvedRevision: approved.version,
          sequence: 2,
          observedAt: new Date(Date.parse(observedAt) + 6000).toISOString(),
          value: 24.25,
          quality: "uncertain",
        },
      ],
    },
    "Edge",
    enrolled.deviceToken,
  );
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Telemetry history" }).click();
  await page
    .getByRole("button", { name: "Download recording REC-TEMP 1" })
    .click();
  const dialog = page.getByRole("dialog");
  await expect(
    dialog.getByRole("heading", { name: "Download recording" }),
  ).toBeVisible();
  const result = page.waitForEvent("download");
  await dialog.getByRole("button", { name: "Download", exact: true }).click();
  const download = await result;
  const saved = await download.path();
  expect(saved).not.toBeNull();
  const data = JSON.parse(await readFile(saved!, "utf8"));
  expect(data.recordingKind).toBe("recorded-telemetry");
  expect(data.entries).toHaveLength(2);
  expect(data.entries[0].observation.value).toBe(22.75);
  expect(data.entries[0].observation.sourceKind).toBe("fixture");
  expect(data.entries[0].observation.approvedRevision).toBe(approved.version);
  expect(data.entries[1].offsetMilliseconds).toBe(6000);
  const mutations: string[] = [];
  page.on("request", (r) => {
    if (["POST", "PUT", "PATCH", "DELETE"].includes(r.method()))
      mutations.push(r.url());
  });
  await page
    .getByRole("button", { name: "Replay recording REC-TEMP 1", exact: true })
    .click();
  await expect(
    dialog.getByRole("heading", { name: "Replay recording", exact: true }),
  ).toBeVisible();
  await dialog
    .getByRole("button", { name: "Load recording", exact: true })
    .click();
  await expect(dialog.getByText("22.75 Cel", { exact: true })).toBeVisible();
  await expect(dialog.getByText("fixture", { exact: true })).toBeVisible();
  await dialog
    .getByRole("slider", { name: "Replay sample", exact: true })
    .press("End");
  await expect(dialog.getByText("24.25 Cel", { exact: true })).toBeVisible();
  await expect(dialog.getByText("uncertain", { exact: true })).toBeVisible();
  await dialog
    .getByRole("slider", { name: "Replay sample", exact: true })
    .press("Home");
  await expect(dialog.getByText("22.75 Cel", { exact: true })).toBeVisible();
  await dialog
    .getByRole("combobox", { name: "Playback speed", exact: true })
    .selectOption("60");
  await dialog
    .getByRole("button", { name: "Play recording", exact: true })
    .click();
  await expect(dialog.getByText("24.25 Cel", { exact: true })).toBeVisible();
  expect(mutations).toEqual([]);
});
