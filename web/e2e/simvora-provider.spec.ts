import { expect, test } from "@playwright/test";
import { createHash, randomUUID } from "node:crypto";
import { once } from "node:events";
import { readFile } from "node:fs/promises";
import { createServer } from "node:http";
import { isDeepStrictEqual } from "node:util";

// Run through scripts/browser-test.sh. Only the external Studio boundary is simulated.
test("a released Studio run creates one immutable SIL draft and preserves a failed outcome", async ({
  page,
  baseURL,
}) => {
  const origin = process.env.Simvora__BaseUrl;
  expect(origin).toBe("http://127.0.0.1:5189");
  const token = (
    await readFile(process.env.Simvora__Mappings__0__TokenFile!, "utf8")
  ).trim();
  await page.goto("/login");
  await page.getByLabel("Username").fill("e2e-admin");
  await page
    .getByLabel("Password", { exact: true })
    .fill(process.env.AXONFORGE_E2E_PASSWORD!);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "Profile", exact: true }),
  ).toBeVisible();
  const me = await page.request.get("/api/backend/identity/me");
  expect(me.ok()).toBeTruthy();
  const { actorId } = await me.json();
  async function create(path: string, data: unknown) {
    const response = await page.request.post("/api/backend/" + path, {
      headers: { Origin: baseURL! },
      data,
    });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  }
  const code = "STUDIO-E2E";
  const site = await create("workspace/sites", {
    code,
    name: "Simulation laboratory",
  });
  const asset = await create("assets", {
    siteId: site.id,
    code,
    name: "Virtual pump",
    status: "planned",
  });
  const profile = await create("equipment-profiles", {
    assetId: asset.id,
    revision: 1,
    name: "Pump simulation",
    manufacturer: "Fixture",
    model: "S1",
    documentReference: "SPEC-01",
  });
  const revision = await create(
    "equipment-profiles/" + profile.id + "/approve",
    {
      version: profile.version,
      approvalReference: "REVIEW-01",
    },
  );
  const project = await create("engineering/project", {
    profileId: profile.id,
    data: {
      code,
      name: "Pump pressure study",
      reference: "PLAN-01",
      detail: "Software only",
    },
  });

  const scope = {
    schemaVersion: 1,
    workspaceId: "33333333-3333-4333-8333-333333333333",
  };
  const lookup = {
    ...scope,
    externalOrganizationId: "studio-fixture",
    externalUserId: actorId,
    runId: randomUUID(),
  };
  const release = {
    ...lookup,
    simulationId: randomUUID(),
    revision: 3,
    completedAt: new Date(Date.now() - 60000).toISOString(),
    summary: "Fixture pressure exceeded the test limit",
    outcome: "fail",
    sourceKind: "external-simulation",
    resultSha256: createHash("sha256")
      .update('{"pressure": 120}')
      .digest("hex"),
  };
  const item = {
    referenceId: randomUUID(),
    kind: "engineering-template",
    sourceId: "pump-study",
    title: "Pressure study",
    description: "Loopback provider",
    domainIds: [],
    tags: ["fixture"],
  };
  const root = "/api/integration/v1/provider/";
  const provider = createServer(async (req, res) => {
    const url = new URL(req.url!, origin);
    function send(status: number, body: unknown) {
      res.writeHead(status, { "Content-Type": "application/json" });
      res.end(JSON.stringify(body));
    }
    if (req.headers.authorization !== "Bearer " + token) return send(401, {});
    if (req.method === "GET" && url.pathname === root + "capabilities")
      return send(200, {
        ...scope,
        catalog: true,
        launch: false,
        results: true,
      });
    if (req.method === "GET" && url.pathname === root + "catalog")
      return send(200, {
        ...scope,
        page: 1,
        pageSize: Number(url.searchParams.get("size")),
        total: 1,
        items: [item],
      });
    if (req.method === "POST" && url.pathname === root + "results") {
      try {
        let body = "";
        for await (const chunk of req) body += chunk;
        // No local equipment or project data may cross the provider boundary.
        if (isDeepStrictEqual(JSON.parse(body), lookup))
          return send(200, release);
      } catch {
        return send(400, {});
      }
    }
    send(404, {});
  });
  provider.listen(5189, "127.0.0.1");
  await once(provider, "listening");
  try {
    await page.getByRole("link", { name: "Simulation catalog" }).click();
    await expect(
      page.getByRole("cell", { name: item.title, exact: true }),
    ).toBeVisible();
    async function selectProject() {
      await page.getByRole("button", { name: "Import result" }).click();
      await page
        .getByRole("combobox", { name: "Project", exact: true })
        .selectOption(project.id);
      await expect(
        page.getByText("Equipment profile revision " + revision.version),
      ).toBeVisible();
    }
    async function submit(id: string, status: number) {
      await page.getByLabel("Studio run ID").fill(id);
      const response = page.waitForResponse(
        "**/api/backend/integrations/simvora/results/import",
      );
      await page.getByRole("button", { name: "Import draft" }).click();
      expect((await response).status()).toBe(status);
    }
    await selectProject();
    await submit(randomUUID(), 404);
    await expect(page.getByRole("dialog").getByRole("alert")).toContainText(
      "Check your Studio account link",
    );
    await submit(lookup.runId, 201);
    await expect(
      page.getByText(/Studio result saved as simulation draft/),
    ).toBeVisible();
    await selectProject();
    await submit(lookup.runId, 409);
    await expect(page.getByRole("dialog").getByRole("alert")).toContainText(
      "already been imported",
    );
    await page.goto("/validation-evidence");
    const title = "Simvora simulation " + release.simulationId + " revision 3";
    const row = page.getByRole("row").filter({ hasText: title });
    await expect(row).toHaveCount(1);
    for (const name of ["external-simulation", "draft", "sil", "fail"])
      await expect(row.getByRole("cell", { name, exact: true })).toBeVisible();
    await expect(
      row.getByRole("button", { name: "Edit " + title }),
    ).toHaveCount(0);
    await row.getByRole("button", { name: "View " + title }).click();
    const download = page.waitForEvent("download");
    await page.getByRole("button", { name: "Download verified bytes" }).click();
    const saved = await download;
    expect(saved.suggestedFilename()).toBe("simulation-result.json");
    expect(await readFile((await saved.path())!, "utf8")).toBe(
      JSON.stringify(release),
    );
  } finally {
    provider.close();
    provider.closeAllConnections();
  }
});
