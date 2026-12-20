import { expect, test } from "@playwright/test";
import { readFile } from "node:fs/promises";

test("controller sandbox records virtual and browser gamepad fixture inputs without network commands", async ({
  page,
}) => {
  await page.addInitScript(() => {
    const pad = {
      id: "fixture-only",
      connected: true,
      index: 0,
      mapping: "standard",
      axes: [0.25, -0.5, 0, 1],
      buttons: Array.from({ length: 16 }, (_, i) => ({
        pressed: i === 3,
        touched: i === 3,
        value: i === 3 ? 1 : 0,
      })),
    };
    Object.defineProperty(navigator, "getGamepads", {
      configurable: true,
      value: () => [pad, null, null, null],
    });
    window.addEventListener("fixture-disconnect", () => {
      pad.connected = false;
    });
  });
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page.getByLabel("Password").fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page
    .getByRole("link", { name: "Controller training", exact: true })
    .click();
  await expect(
    page.getByRole("heading", { name: "Controller training", exact: true }),
  ).toBeVisible();
  const mutations: string[] = [];
  page.on("request", (r) => {
    if (["POST", "PUT", "PATCH", "DELETE"].includes(r.method()))
      mutations.push(r.url());
  });
  await page.getByLabel("Left X", { exact: true }).fill("0.5");
  await page.getByLabel("Virtual button A", { exact: true }).check();
  await page
    .getByRole("button", { name: "Start recording", exact: true })
    .click();
  await expect(
    page.getByLabel("Left X recorded value", { exact: true }),
  ).toHaveText("0.50");
  await expect(page.getByLabel("Pressed buttons", { exact: true })).toHaveText(
    "0",
  );
  await page.getByLabel("Left X", { exact: true }).fill("-0.5");
  await expect(
    page.getByLabel("Left X recorded value", { exact: true }),
  ).toHaveText("-0.50");
  await page
    .getByRole("button", { name: "Stop recording", exact: true })
    .click();
  await expect(
    page.getByRole("status", { name: "Recording status" }),
  ).toContainText("Recording stopped");
  await page.getByLabel("Replay sample", { exact: true }).press("End");
  await expect(
    page.getByLabel("Left X recorded value", { exact: true }),
  ).toHaveText("-0.50");
  const event = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Download trace", exact: true })
    .click();
  const file = await event;
  const trace = JSON.parse(await readFile((await file.path())!, "utf8"));
  expect(trace.provenance).toBe("virtual-controller-training");
  expect(trace.source).toBe("virtual");
  expect(trace.samples[0].axes).toEqual([0.5, 0, 0, 0]);
  expect(trace.samples[0].buttons).toEqual([0]);
  await page
    .getByRole("combobox", { name: "Input source", exact: true })
    .selectOption("browser-gamepad");
  await page
    .getByRole("button", { name: "Scan controllers", exact: true })
    .click();
  await page
    .getByRole("combobox", { name: "Gamepad", exact: true })
    .selectOption("0");
  await page
    .getByRole("button", { name: "Start recording", exact: true })
    .click();
  await expect(
    page.getByLabel("Left X recorded value", { exact: true }),
  ).toHaveText("0.25");
  await expect(page.getByLabel("Pressed buttons", { exact: true })).toHaveText(
    "3",
  );
  await page.evaluate(() =>
    window.dispatchEvent(new Event("fixture-disconnect")),
  );
  await expect(
    page.getByRole("status", { name: "Recording status" }),
  ).toContainText("gamepad disconnected");
  const recorded = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Download trace", exact: true })
    .click();
  const gamepadTrace = JSON.parse(
    await readFile((await (await recorded).path())!, "utf8"),
  );
  expect(gamepadTrace.source).toBe("browser-gamepad");
  expect(gamepadTrace.stopReason).toBe("disconnected");
  expect(gamepadTrace.samples[0].axes).toEqual([0.25, -0.5, 0, 1]);
  expect(JSON.stringify(gamepadTrace)).not.toContain("fixture-only");
  await page
    .getByRole("combobox", { name: "Input source", exact: true })
    .selectOption("virtual");
  await page
    .getByRole("button", { name: "Start recording", exact: true })
    .click();
  await page.evaluate(() => window.dispatchEvent(new Event("blur")));
  await expect(
    page.getByRole("status", { name: "Recording status" }),
  ).toContainText("browser lost focus");
  expect(mutations).toEqual([]);
});
