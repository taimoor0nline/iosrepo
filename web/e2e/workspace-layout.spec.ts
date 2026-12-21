import { expect, test } from "@playwright/test";

test("administrator routes load without horizontal page overflow at every supported width", async ({
  page,
  baseURL,
}) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  page.on("response", (response) => {
    const path = new URL(response.url()).pathname;
    if (path.startsWith("/api/backend/") && response.status() >= 400)
      errors.push(`${path} returned ${response.status()}`);
  });
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page
    .getByLabel("Password", { exact: true })
    .fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  const links = page.locator("#main-navigation a[href]");
  await expect(links.first()).toBeVisible();
  const routes = await links.evaluateAll((items) =>
    items.map((item) => (item as HTMLAnchorElement).pathname),
  );
  expect(new Set(routes).size).toBe(routes.length);
  expect(routes.length).toBeGreaterThanOrEqual(37);

  for (const route of routes) {
    await test.step(route, async () => {
      await page.setViewportSize({ width: 1440, height: 900 });
      const response = await page.goto(route);
      expect(response?.status()).toBe(200);
      await expect(page).toHaveURL(new URL(route, baseURL).href);
      await expect(page.locator("h1")).toBeVisible();
      await expect(
        page.locator('#main-navigation a[aria-current="page"]'),
      ).toHaveAttribute("href", route);
      await page.waitForLoadState("networkidle");
      await page.evaluate(() => document.fonts.ready.then(() => undefined));
      for (const width of [1440, 1024, 768, 360]) {
        await page.setViewportSize({ width, height: 900 });
        await expect(page.locator("h1")).toBeVisible();
        // Grids may scroll internally. The whole document must fit the screen.
        const content = await page.evaluate(
          () => document.documentElement.scrollWidth,
        );
        expect(content, `${route} at ${width}px`).toBeLessThanOrEqual(width);
      }
      await expect(
        page.getByRole("alert").filter({ hasText: /\S/ }),
      ).toHaveCount(0);
      expect(errors).toEqual([]);
    });
  }
});
