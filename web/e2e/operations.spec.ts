import { createHash, createPublicKey, verify } from "node:crypto";
import { readFile, writeFile } from "node:fs/promises";
import { expect, test } from "@playwright/test";

test("workspace audit export is independently verifiable and provider status is explicit", async ({
  page,
}, testInfo) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page
    .getByLabel("Password", { exact: true })
    .fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Operations", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Provider recovery" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Signed audit export" }),
  ).toBeVisible();
  await expect(
    page.getByRole("heading", { name: "Gateway communication health" }),
  ).toBeVisible();
  const health = await page.request.get(
    "/api/backend/workspace/health-summary",
  );
  expect(health.ok()).toBeTruthy();
  expect((await health.json()).workspaceId).toBe(
    "22222222-2222-4222-8222-222222222222",
  );
  const status = await (
    await page.request.get("/api/backend/workspace/provider-recovery")
  ).json();
  expect(status.auditExportEnabled).toBe(true);
  expect(status.corePlatform.state).toBe("disabled");
  expect(status.simvora.state).toBe("disabled");
  const date = new Date().toISOString().slice(0, 10);
  await page.getByLabel("From (UTC)").fill(date);
  await page.getByLabel("Through (UTC)").fill(date);
  const download = page.waitForEvent("download");
  await page.getByRole("button", { name: "Download", exact: true }).click();
  const exported = JSON.parse(
    await readFile((await (await download).path())!, "utf8"),
  );
  const publicKey = createPublicKey(
    await readFile(process.env.AuditExport__SigningKeyFile!),
  );
  const spki = publicKey.export({ type: "spki", format: "der" });
  const payload = Buffer.from(exported.payload, "base64");
  const signature = Buffer.from(exported.signature, "base64");
  expect(exported.schemaVersion).toBe(1);
  expect(exported.algorithm).toBe("ECDSA-P256-SHA256-DER");
  expect(exported.keyId).toBe(createHash("sha256").update(spki).digest("hex"));
  expect(verify("sha256", payload, publicKey, signature)).toBe(true);
  expect(
    verify(
      "sha256",
      Buffer.concat([payload, Buffer.from(" ")]),
      publicKey,
      signature,
    ),
  ).toBe(false);
  const audit = JSON.parse(payload.toString("utf8"));
  expect(audit.organizationId).toBe("11111111-1111-4111-8111-111111111111");
  expect(audit.workspaceId).toBe("22222222-2222-4222-8222-222222222222");
  expect(audit.from).toBe(date);
  expect(audit.to).toBe(date);
  expect(
    audit.events.some(
      (event: { action: string }) => event.action === "bootstrap",
    ),
  ).toBe(true);
  expect(payload.toString("utf8")).not.toContain(
    process.env.AXONFORGE_E2E_PASSWORD!,
  );
  await expect(page.getByRole("status")).toContainText(
    "Signed export prepared",
  );
  await page.screenshot({
    path: testInfo.outputPath("operations.png"),
    fullPage: true,
  });
  await writeFile(testInfo.outputPath("operations.url.txt"), page.url());
});
