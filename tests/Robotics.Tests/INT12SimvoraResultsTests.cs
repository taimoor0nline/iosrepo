using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Robotics.Application.Assets;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT12SimvoraResultsTests
{
    private const string Api = "/api/v1/integrations/simvora/";
    private const string Import = Api + "results/import";
    private const string Provider = "/api/integration/v1/provider/";

    [Fact]
    public void Exchange_requires_a_canonical_studio_workspace_and_an_explicit_organization_link()
    {
        SimvoraSettings Config(string workspace, string org, bool exchange = true) => new()
        {
            Enabled = true, BaseUrl = "https://studio.example.invalid", ResultsEnabled = exchange,
            Mappings = [new() { OrganizationId = Guid.NewGuid(), WorkspaceId = Guid.NewGuid(),
                ProviderWorkspaceId = workspace, ExternalOrganizationId = org,
                TokenFile = Path.GetFullPath("unused-token-file") }]
        };
        Assert.NotNull(Config("legacy-catalog", "", false).Validate(false));
        Assert.Throws<InvalidOperationException>(() => Config("legacy-catalog", "mapped").Validate(false));
        Assert.Throws<InvalidOperationException>(() => Config(Guid.Empty.ToString(), "mapped").Validate(false));
        Assert.Throws<InvalidOperationException>(() => Config(Guid.NewGuid().ToString(), "").Validate(false));
    }

    [Fact]
    public async Task Results_require_a_scoped_grant_and_an_exact_project_and_preserve_the_released_simulation()
    {
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "fixture.simvora.results");
            var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0", "--Logging:LogLevel:Default=Warning"]);
            await using var studio = builder.Build();
            var scope = new RecordScope(Guid.NewGuid(), Guid.NewGuid());
            var workspace = Guid.NewGuid();
            var simulation = Guid.NewGuid();
            var run = Guid.NewGuid();
            var actor = Guid.Empty;
            var enabled = false;
            var calls = 0;
            var error = 0;
            byte[] response = [];
            Func<Task> beforeResponding = () => Task.CompletedTask;
            studio.MapGet(Provider + "capabilities", () => Results.Ok(new
            {
                schemaVersion = 1, workspaceId = workspace, catalog = true, results = enabled, launch = false
            }));
            studio.MapPost(Provider + "results", async (HttpContext ctx) =>
            {
                Interlocked.Increment(ref calls);
                Assert.Equal("Bearer fixture.simvora.results", ctx.Request.Headers.Authorization.ToString());
                var request = await ctx.Request.ReadFromJsonAsync<JsonElement>();
                Assert.Equal(5, request.EnumerateObject().Count());
                Assert.Equal(1, request.GetProperty("schemaVersion").GetInt32());
                Assert.Equal(workspace, request.GetProperty("workspaceId").GetGuid());
                Assert.Equal("mapped-org", request.GetProperty("externalOrganizationId").GetString());
                Assert.Equal(actor, request.GetProperty("externalUserId").GetGuid());
                Assert.Equal(run, request.GetProperty("runId").GetGuid());
                if (error != 0) return Results.Text("private upstream diagnostic", statusCode: error);
                await beforeResponding();
                return Results.Bytes(response, "application/json");
            });
            await studio.StartAsync();
            await using var h = await IdentityHarness.CreateScopedAsync(scope, true,
                "--Simvora:Enabled=true", "--Simvora:ResultsEnabled=true", "--Simvora:AllowLoopbackFixture=true",
                "--Simvora:BaseUrl=" + studio.Urls.Single(), "--Simvora:Mappings:0:OrganizationId=" + scope.OrganizationId,
                "--Simvora:Mappings:0:WorkspaceId=" + scope.WorkspaceId, "--Simvora:Mappings:0:ProviderWorkspaceId=" + workspace,
                "--Simvora:Mappings:0:ExternalOrganizationId=mapped-org", "--Simvora:Mappings:0:TokenFile=" + file);
            actor = h.AdminId;
            var client = h.Client;
            async Task<JsonElement> Post(string path, object data) => await Read(await client.PostAsJsonAsync("/api/v1/" + path, data));
            var site = await Post("workspace/sites", new { code = "STUDIO", name = "Studio fixture" });
            var asset = await Post("assets", new { siteId = site.GetProperty("id"), name = "Plant", code = "S", status = "planned" });
            var profile = await Post("equipment-profiles", new
            {
                assetId = asset.GetProperty("id"), revision = 1, name = "Profile", manufacturer = "Fixture", model = "S", documentReference = "PLAN"
            });
            var profileId = profile.GetProperty("id").GetGuid();
            var approved = await Post($"equipment-profiles/{profileId}/approve", new { version = profile.GetProperty("version"), approvalReference = "REF" });
            var revision = approved.GetProperty("version").GetGuid();
            var project = await Post("engineering/project", new { profileId, data = new { code = "P", name = "Study", reference = "R", detail = "Fixture" } });
            var request = new
            {
                runId = run, projectId = project.GetProperty("id").GetGuid(),
                projectVersion = project.GetProperty("version").GetGuid(), profileRevision = revision
            };
            Task<HttpResponseMessage> Fetch() => client.PostAsJsonAsync(Import, request);
            Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.PostAsJsonAsync(Import, request)).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Fetch()).StatusCode);
            enabled = true;
            Assert.True((await Read(await client.GetAsync(Api + "capabilities"))).GetProperty("resultExchangeEnabled").GetBoolean());
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Import, request with { projectId = Guid.NewGuid() })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Import, request with { projectVersion = Guid.NewGuid() })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Import, request with { profileRevision = Guid.NewGuid() })).StatusCode);
            Assert.Equal(0, calls);
            foreach (var code in new[] { 403, 404, 429 })
            {
                error = code;
                using var denied = await Fetch();
                Assert.Equal(code, (int)denied.StatusCode);
                Assert.DoesNotContain("private upstream diagnostic", await denied.Content.ReadAsStringAsync());
            }
            error = 0;
            var result = new
            {
                schemaVersion = 1, workspaceId = workspace, externalOrganizationId = "mapped-org", externalUserId = actor,
                runId = run, simulationId = simulation, revision = 1, completedAt = DateTime.UtcNow.AddMinutes(-1),
                summary = "Unresolved constraints", outcome = "blocked", resultSha256 = new string('a', 64), sourceKind = "external-simulation"
            };
            foreach (var invalid in new[]
            {
                result with { runId = Guid.NewGuid() }, result with { externalOrganizationId = "unrelated" },
                result with { workspaceId = Guid.NewGuid() }, result with { externalUserId = Guid.NewGuid() },
                result with { sourceKind = "measured" }, result with { outcome = "completed" },
                result with { resultSha256 = "bad" }, result with { completedAt = DateTime.UtcNow.AddHours(1) }
            })
            {
                response = JsonSerializer.SerializeToUtf8Bytes(invalid);
                Assert.Equal(HttpStatusCode.BadGateway, (await Fetch()).StatusCode);
            }
            response = JsonSerializer.SerializeToUtf8Bytes(new { result, privateTrace = "must not be retained" });
            Assert.Equal(HttpStatusCode.BadGateway, (await Fetch()).StatusCode);
            response = JsonSerializer.SerializeToUtf8Bytes(result);
            Guid currentVersion = Guid.Empty;
            beforeResponding = async () =>
            {
                var reviewed = await Post($"engineering/project/{request.projectId}/review",
                    new { version = request.projectVersion, reviewReference = "Review during provider lookup" });
                currentVersion = reviewed.GetProperty("version").GetGuid();
            };
            Assert.Equal(HttpStatusCode.Conflict, (await Fetch()).StatusCode);
            beforeResponding = () => Task.CompletedTask;
            request = request with { projectVersion = currentVersion };
            var attempts = await Task.WhenAll(Fetch(), Fetch());
            var saved = await Read(Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Created));
            Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Conflict);
            var path = "/api/v1/engineering/validation/" + saved.GetProperty("id").GetGuid();
            var record = await Read(await client.GetAsync(path));
            Assert.Equal("draft", record.GetProperty("lifecycle").GetString());
            Assert.Equal("sil", record.GetProperty("category").GetString());
            Assert.Equal("external-simulation", record.GetProperty("evidenceSource").GetString());
            Assert.Equal("blocked", record.GetProperty("outcome").GetString());
            Assert.Equal(request.projectId, record.GetProperty("projectId").GetGuid());
            Assert.Equal(revision, record.GetProperty("profileRevision").GetGuid());
            Assert.True(record.GetProperty("importedResult").GetBoolean());
            Assert.Equal(StoredEvidenceRules.Digest(response), record.GetProperty("digest").GetString());
            var artifact = await Read(await client.GetAsync(path + "/artifact/download"));
            Assert.Equal(response, artifact.GetProperty("base64").GetBytesFromBase64());
        }
        finally { File.Delete(file); }
    }
}
