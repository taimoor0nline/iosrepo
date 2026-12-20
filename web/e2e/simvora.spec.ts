import { test, expect } from "@playwright/test";

test("disabled simulation integration preserves standalone operation", async ({
  page,
}) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page
    .getByLabel("Password", { exact: true })
    .fill(
      process.env.AXONFORGE_E2E_PASSWORD ||
        "Fixture only administrator password 42",
    );
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Simulation catalog" }).click();
  await expect(
    page.getByRole("heading", { name: "Simulation catalog" }),
  ).toBeVisible();
  await expect(
    page.getByText(
      "External simulation integration is disabled. AxonForge remains available in standalone mode.",
    ),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Create", exact: true }),
  ).toHaveCount(0);
  const denied = await page.request.post(
    "/api/backend/integrations/simvora/catalog",
    { data: {} },
  );
  expect(denied.status()).toBe(404);
  await page.getByRole("link", { name: "Assets", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "Assets", exact: true }),
  ).toBeVisible();
});
