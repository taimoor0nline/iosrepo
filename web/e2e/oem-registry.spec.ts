import { expect, test } from "@playwright/test";
import { execFileSync } from "node:child_process";
import { readFile, writeFile } from "node:fs/promises";

test("OEM revisions preserve custom values and separate approval from draft import", async ({
  page,
}, testInfo) => {
  const base =
    (process.env.AXONFORGE_API_URL || "http://127.0.0.1:5080") + "/api/v1/";
  const password = process.env.AXONFORGE_E2E_PASSWORD!;
  async function signIn(username: string) {
    const response = await page.request.post(base + "identity/login", {
      data: { username, password },
    });
    expect(response.ok()).toBeTruthy();
    return { Authorization: "Bearer " + (await response.json()).token };
  }
  const headers = await signIn("e2e-admin");
  async function post(endpoint: string, data: unknown, auth = headers) {
    const result = await page.request.post(base + endpoint, {
      headers: auth,
      data,
    });
    expect(result.ok(), await result.text()).toBeTruthy();
    return result.json();
  }
  const users = await page.request.get(
    base + "identity/users?search=e2e-admin",
    { headers },
  );
  const admin = (await users.json()).items.find(
    (x: { username: string }) => x.username === "e2e-admin",
  );
  await post("identity/users", {
    username: "oem-web-reviewer",
    displayName: "OEM web reviewer",
    password,
    roleId: admin.roleId,
  });
  const reviewer = await signIn("oem-web-reviewer");
  const site = await post("workspace/sites", {
    code: "OEM-WEB",
    name: "OEM workshop",
  });
  const asset = await post("assets", {
    siteId: site.id,
    code: "OEM-WEB",
    name: "OEM test fixture",
    status: "planned",
  });
  const profile = await post("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "OEM test profile",
    manufacturer: "Virtual maker",
    model: "ABC",
    documentReference: "OEM-REF",
  });
  const path = "equipment-profiles/" + profile.id;
  await post(path + "/approve", {
    version: profile.version,
    approvalReference: "TEST",
  });
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(password);
  const click = (name: string) =>
    page.getByRole("button", { name, exact: true }).click();
  await click("Sign in");
  await page
    .getByRole("link", { name: "Equipment profiles", exact: true })
    .click();
  const open = "OEM configuration for OEM test profile";
  await click(open);
  await click("Create draft");
  await page.getByLabel("Change reference").fill("OEM-TEST-1");
  await click("Add parameter");
  const parameter = page.getByRole("group", { name: /Parameter 1/ });
  await parameter.getByLabel("Key", { exact: true }).fill("shaft.rating");
  await parameter.getByLabel("Label", { exact: true }).fill("Speed");
  await parameter.getByLabel("Value type").selectOption("number");
  const value = "9007199254740993.05";
  await parameter.getByLabel("Value", { exact: true }).fill(value);
  await click("Add signal");
  const signal = page.getByRole("group", { name: /Signal 1/ });
  await signal.getByLabel("Key", { exact: true }).fill("fluid.temperature");
  await signal.getByLabel("Label", { exact: true }).fill("درجة الحرارة");
  await signal.getByLabel("Unit", { exact: true }).fill("°C");
  await signal.getByLabel("Protocol").fill("custom.bus");
  await signal.getByLabel("Source reference").fill("Test sensor");
  await signal.getByLabel("Settings (JSON object)").fill('{"register":42}');
  for (const width of [360, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    expect(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    ).toBeTruthy();
  }
  await click("Save draft");
  await expect(page.getByText(value, { exact: true })).toBeVisible();
  await expect(page.getByText("درجة الحرارة", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Approve draft" })).toHaveCount(
    0,
  );
  await expect(page.getByRole("button", { name: "Export JSON" })).toHaveCount(
    0,
  );
  const registry = await (
    await page.request.get(base + path + "/oem", { headers })
  ).json();
  await post(
    path + "/oem",
    {
      action: "approve",
      reference: "OEM-WEB-ACCEPT",
      profileRevision: registry.profileRevision,
      version: registry.version,
    },
    reviewer,
  );
  await click("Back");
  await click(open);
  const download = page.waitForEvent("download");
  await click("Export JSON");
  const bytes = await readFile((await (await download).path())!);
  const exported = JSON.parse(bytes.toString("utf8"));
  expect(exported.parameters[0].value).toBe(value);
  expect(exported.readOnly).toBe(true);
  await click("Create draft");
  await click("Remove parameter 1");
  await click("Remove signal 1");
  await page.getByLabel("Import JSON (optional)").setInputFiles({
    name: "config.json",
    mimeType: "application/json",
    buffer: bytes,
  });
  await expect(page.getByLabel("Value", { exact: true })).toHaveValue(value);
  await page.getByLabel("Change reference").fill("OEM-TEST-2");
  await click("Save draft");
  await click("Discard draft");
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Discard reference").fill("DISCARD-TEST");
  await dialog.getByRole("button", { name: "Discard draft" }).click();
  await expect(page.getByText("OEM-WEB-ACCEPT", { exact: true })).toBeVisible();

  // Exercise the operator's CSV converter and the real draft importer together.
  const sheet = testInfo.outputPath("mapping.csv");
  const converted = testInfo.outputPath("draft.json");
  await writeFile(
    sheet,
    [
      "kind,key,label,unit,type,value,protocol,sourceRef,settings",
      "parameter,shaft.rating,Speed,rpm,number," + value + ",,,",
      "parameter,enabled,Monitoring enabled,,boolean,false,,,",
      'signal,fluid.temperature,درجة الحرارة,°C,,,custom.bus,Test sensor,"{""register"":42,""scale"":0.10000000000000000001}"',
      'signal,tank.pressure,Line pressure,kPa,,,modbus-tcp,tank.pressure,"{""unitId"":1,""register"":100,""registerTable"":""input"",""registerFormat"":""u16"",""scale"":0.1}"',
    ].join("\n"),
    { mode: 0o600 },
  );
  execFileSync("python3", [
    "-B",
    "../tools/integration/oem_sheet.py",
    "--sheet",
    sheet,
    "--output",
    converted,
  ]);
  await click("Create draft");
  page.once("dialog", (dialog) => dialog.accept());
  await page.getByLabel("Import JSON (optional)").setInputFiles(converted);
  await expect(
    page
      .getByRole("group", { name: /Signal 2/ })
      .getByLabel("Source reference"),
  ).toHaveValue("tank.pressure");
  await page.getByLabel("Change reference").fill("OEM-SHEET-1");
  await click("Save draft");
  await expect(page.getByText("Line pressure", { exact: true })).toBeVisible();
  await page.screenshot({
    path: testInfo.outputPath("oem-mapping.png"),
    fullPage: true,
  });
  await writeFile(testInfo.outputPath("oem-mapping.url.txt"), page.url());
  const saved = await (
    await page.request.get(base + path + "/oem", { headers })
  ).json();
  expect(saved.active.approvalReference).toBe("OEM-WEB-ACCEPT");
  expect(saved.draft.approvedBy).toBeNull();
  expect(saved.draft.parameters.map((p: { value: string }) => p.value)).toEqual(
    [value, "false"],
  );
  expect(saved.draft.signals[0]).toMatchObject({
    label: "درجة الحرارة",
    protocol: "custom.bus",
    settings: '{"register":42,"scale":0.10000000000000000001}',
  });
  expect(saved.draft.signals[1]).toMatchObject({
    protocol: "modbus-tcp",
    sourceRef: "tank.pressure",
    settings:
      '{"unitId":1,"register":100,"registerTable":"input","registerFormat":"u16","scale":0.1}',
  });
  expect(saved.allowedActions).not.toContain("approve");
});
