using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Robotics.Application.Workspaces;
using Microsoft.AspNetCore.Http;
using Robotics.Api;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Xunit;

namespace Robotics.Tests;

public sealed class INT26PlatformAdministrationTests
{
    private const string Platform = "/api/v1/platform";
    private const string Organizations = Platform + "/organizations";
    private const string Workspaces = Platform + "/workspaces";
    private const string Password = "Fixtures only! 26-organization";

    private static async Task<WebApplication> GrantedAppAsync(IdentityHarness h, params string[] args)
    {
        await using var stamp = h.Source.CreateCommand("SELECT encode(sha256(password_salt),'hex') FROM identity_accounts WHERE id=@id");
        stamp.Parameters.AddWithValue("id",h.AdminId);
        const string entry = "--PlatformAdministration:Administrators:0:";
        var app = RoboticsWebApp.Build(["--ConnectionStrings:Registry=" + h.ConnectionString,
            args.Contains("--Commercial:AllowLoopbackFixture=true") ? "--environment=Development" : "--environment=Production",
            "--urls=http://127.0.0.1:0", "--Logging:LogLevel:Default=Warning",
            entry + "OrganizationId=" + h.Scope.OrganizationId, entry + "WorkspaceId=" + h.Scope.WorkspaceId,
            entry + "ActorId=" + h.AdminId, entry + "CredentialStamp=" + (string)(await stamp.ExecuteScalarAsync())!, ..args]);
        await app.StartAsync();
        return app;
    }

    private static HttpClient AdminClient(IdentityHarness h, WebApplication app)
    {
        var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = h.Client.DefaultRequestHeaders.Authorization;
        return client;
    }

    private static object Create(string username) => new
    {
        organizationName = "Delta", workspaceName = "Assembly", username, displayName = "Owner", password = Password
    };

    private static async Task<bool> CanManage(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>(Platform + "/access")).GetProperty("canManage").GetBoolean();

    [Fact]
    public async Task Workspace_administrators_are_not_platform_administrators_even_after_provisioning()
    {
        await using var h = await IdentityHarness.CreateAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Workspaces)).StatusCode);
        Assert.False(await CanManage(h.Client));
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Client.GetAsync(Workspaces)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Client.PostAsJsonAsync(Organizations, Create("blocked"))).StatusCode);

        await using var app = await GrantedAppAsync(h);
        using var client = AdminClient(h, app);
        Assert.True(await CanManage(client));
        var response = await client.PostAsJsonAsync(Organizations, Create("delta-owner"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var scope = (await response.Content.ReadFromJsonAsync<RecordScope>())!;
        using var owner = new HttpClient { BaseAddress = client.BaseAddress };
        var login = await owner.PostAsJsonAsync("/api/v1/identity/login", new { username = "delta-owner", password = Password });
        var session = (await login.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",session.Token);
        Assert.False(await CanManage(owner));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(Workspaces)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync($"{Organizations}/{scope.OrganizationId}",
            new {name="Changed",version=Guid.NewGuid()})).StatusCode);

        var path = $"{Organizations}/{scope.OrganizationId}/workspaces";
        var second = new { workspaceName = "Finishing", username = "finishing", displayName = "Owner", password = Password };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(path, second)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"{Organizations}/{Guid.NewGuid()}/workspaces", second)).StatusCode);
        var other = await client.PostAsJsonAsync(path, second);
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
        var secondScope = (await other.Content.ReadFromJsonAsync<RecordScope>())!;
        Assert.Equal(scope.OrganizationId, secondScope.OrganizationId);
        Assert.NotEqual(scope.WorkspaceId, secondScope.WorkspaceId);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path, second)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Organizations, Create("delta-owner"))).StatusCode);

        var exportPath = $"{Organizations}/{scope.OrganizationId}/catalog-export";
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(exportPath,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{Organizations}/{Guid.NewGuid()}/catalog-export",null)).StatusCode);
        var export=(await (await client.PostAsync(exportPath,null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal(scope.OrganizationId,export.GetProperty("organizationId").GetGuid());
        Assert.Equal(2,export.GetProperty("workspaces").GetArrayLength());
        Assert.All(export.GetProperty("workspaces").EnumerateArray(),row=>Assert.Equal(scope.OrganizationId,row.GetProperty("organizationId").GetGuid()));
        Assert.DoesNotContain(Password,export.GetRawText());
        Assert.DoesNotContain(h.Scope.WorkspaceId.ToString(),export.GetRawText());
        Assert.Equal(1L, (long)(await h.Source.CreateCommand("SELECT count(*) FROM identity_events WHERE action='platform.organization.catalog-exported'").ExecuteScalarAsync())!);
        var filter = $"{Workspaces}?organizationId={scope.OrganizationId}&pageSize=10&sortBy=workspaceName&sortDirection=desc";
        var page = await client.GetFromJsonAsync<JsonElement>(filter);
        Assert.Equal(2,page.GetProperty("totalCount").GetInt64());
        var first = page.GetProperty("items")[0];
        Assert.Equal(secondScope.WorkspaceId, first.GetProperty("id").GetGuid());
        Assert.Equal("Finishing", first.GetProperty("workspaceName").GetString());
        var rename = new {name="Delta Works",version=first.GetProperty("organizationVersion").GetGuid()};
        var url = $"{Organizations}/{scope.OrganizationId}";
        (await client.PutAsJsonAsync(url, rename)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, rename)).StatusCode);
        var renamed = await client.GetFromJsonAsync<JsonElement>(Workspaces+"?search=delta%20works");
        Assert.Equal(2,renamed.GetProperty("totalCount").GetInt64());
        Assert.Equal(3,renamed.GetProperty("unfilteredCount").GetInt64());
        var empty = await client.GetFromJsonAsync<JsonElement>(filter+"&page=2");
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Equal(2,empty.GetProperty("totalCount").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Workspaces+"?sortBy=password")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Workspaces+"?pageSize=999")).StatusCode);
        var creator = first.GetProperty("createdBy").GetGuid();
        var audited = await client.GetFromJsonAsync<JsonElement>($"{Workspaces}?createdBy={creator}&updatedBy={creator}");
        Assert.Equal(1, audited.GetProperty("totalCount").GetInt64());
        Assert.Equal(secondScope.WorkspaceId, audited.GetProperty("items")[0].GetProperty("id").GetGuid());
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events WHERE actor_id=@id AND organization_id=@org AND workspace_id=@work
                AND action IN ('platform.organization.created','platform.workspace.provisioned','platform.organization.renamed')
            """);
        audit.Parameters.AddWithValue("id",h.AdminId);
        audit.Parameters.AddWithValue("org",h.Scope.OrganizationId);
        audit.Parameters.AddWithValue("work",h.Scope.WorkspaceId);
        Assert.Equal(4L,await audit.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Switched_sessions_and_reset_credentials_cannot_use_the_pinned_grant()
    {
        await using var h = await IdentityHarness.CreateAsync();
        await using var app = await GrantedAppAsync(h);
        using var client = AdminClient(h, app);
        Assert.True(await CanManage(client));
        const string identity = "/api/v1/identity";
        const string access = identity + "/workspaces";
        (await client.PostAsJsonAsync(Organizations, Create("other-admin"))).EnsureSuccessStatusCode();
        using var other = new HttpClient { BaseAddress = client.BaseAddress };
        var login = await other.PostAsJsonAsync(identity + "/login", new { username = "other-admin", password = Password });
        var session = (await login.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        (await other.PostAsJsonAsync(access + "/link", new
        {
            currentPassword = Password, username = "admin", password = IdentityHarness.AdminPassword
        })).EnsureSuccessStatusCode();
        var menu = (await other.GetFromJsonAsync<WorkspaceAccessList>(access))!;
        var target = Assert.Single(menu.Items, item => !item.Home);
        var switched = await other.PostAsJsonAsync(access + "/switch", new { target.Id });
        var linked = (await switched.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", linked.Token);
        Assert.Equal(h.AdminId, (await other.GetFromJsonAsync<JsonElement>(identity + "/me")).GetProperty("actorId").GetGuid());
        Assert.False(await CanManage(other));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(Organizations, Create("linked"))).StatusCode);

        // A second workspace administrator may recover the local identity, but its new
        // credential is not approved for the platform directory.
        (await client.PostAsJsonAsync(identity + "/users", new
        {
            username = "second", displayName = "Local admin", password = Password, roleId = h.AdminRoleId
        })).EnsureSuccessStatusCode();
        var alternate = await client.PostAsJsonAsync(identity + "/login", new { username = "second", password = Password });
        var local = (await alternate.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", local.Token);
        var recovery = await client.PostAsync($"{identity}/users/{h.AdminId}/recovery", null);
        var token = (await recovery.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        (await client.PostAsJsonAsync(identity + "/password/reset", new { token, newPassword = Password })).EnsureSuccessStatusCode();
        var reset = await client.PostAsJsonAsync(identity + "/login", new { username = "admin", password = Password });
        var recovered = (await reset.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recovered.Token);
        Assert.False(await CanManage(client));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Workspaces)).StatusCode);
    }

    [Fact]
    public async Task Standalone_ids_are_generated_and_commercial_provisioning_requires_verified_mapping_and_entitlement()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var org = Guid.NewGuid();
        var work = Guid.NewGuid();
        var request = new {organizationName="Mapped",workspaceName="First",username="operator",displayName="Operator",
            password=Password,organizationId=org,workspaceId=work};
        await using var standalone = await GrantedAppAsync(h);
        using var client = AdminClient(h, standalone);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(Organizations,request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(Organizations,new {organizationName="A",workspaceName="B",
            username="operator",displayName="Operator",password=Password,roleId=h.AdminRoleId})).StatusCode);
        await using var commercial = await GrantedAppAsync(h,"--Commercial:Enabled=true","--Commercial:BaseUrl=https://example.invalid",
            "--Commercial:FeatureCode=axonforge.access","--Commercial:Mappings:0:TenantId="+Guid.NewGuid(),
            "--Commercial:Mappings:0:OrganizationId="+org,"--Commercial:Mappings:0:WorkspaceId="+work,
            "--Commercial:Mappings:0:KeyFile="+Path.GetFullPath("not-present-fixture.txt"));
        using var mapped = AdminClient(h, commercial);
        Assert.Equal(HttpStatusCode.BadRequest,(await mapped.PostAsJsonAsync(Organizations,Create("operator"))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await mapped.PostAsJsonAsync(Organizations,request)).StatusCode);
        // The host command must enforce the same provider policy as the UI.
        using var scope = commercial.Services.CreateScope();
        var provisioner = scope.ServiceProvider.GetRequiredService<IWorkspaceProvisioning>();
        await Assert.ThrowsAsync<CommercialProvisioningException>(() => provisioner.ProvisionAsync(
            new RecordScope(org,work), "Mapped","First","operator","Operator",Password));
        await using var count = h.Source.CreateCommand("SELECT count(*) FROM organization_catalog");
        Assert.Equal(1L,await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Only_verified_entitled_commercial_tenants_can_allocate_their_exact_mapped_scope_once()
    {
        var tenant = Guid.NewGuid();
        var org = Guid.NewGuid();
        var work = Guid.NewGuid();
        var key = Path.GetTempFileName();
        const string productCode = "AXONFORGE";
        const string featureCode = "axonforge.access";
        const string credential = "sk_platform_fixture_only";
        try
        {
            await File.WriteAllTextAsync(key, credential);
            var builder = WebApplication.CreateBuilder(["--urls=http://127.0.0.1:0","--Logging:LogLevel:Default=Warning"]);
            await using var upstream = builder.Build();
            var foreign = true;
            var entitled = false;
            bool Authorized(HttpContext ctx) => ctx.Request.Headers["X-API-Key"] == credential &&
                ctx.Request.Headers["X-Product-Code"] == productCode;
            upstream.MapGet($"/api/v1/product-integration/identity/{tenant}/snapshot", (HttpContext ctx) =>
                !Authorized(ctx) ? Results.Unauthorized() : Results.Ok(new
                {
                    tenantId = foreign ? Guid.NewGuid() : tenant, provider = "coreplatform-saas",
                    revision = new string('a',64), issuedAt = DateTimeOffset.UtcNow,
                    entries = new[] {new {subject = Guid.NewGuid(), displayName = "Fixture", active = true}}
                }));
            upstream.MapGet($"/api/v1/product-integration/tenants/{tenant}/lifecycle", (HttpContext ctx) =>
                !Authorized(ctx) ? Results.Unauthorized() : Results.Ok(new
                {
                    tenantId = tenant, productCode, status = "active", subscriptionStatus = "active", active = true,
                    issuedAt = DateTimeOffset.UtcNow, expiresAt = DateTimeOffset.UtcNow.AddMinutes(2), revision = "1"
                }));
            upstream.MapGet($"/api/v1/product-integration/entitlements/{tenant}/{featureCode}", (HttpContext ctx) =>
                !Authorized(ctx) ? Results.Unauthorized() : Results.Ok(new
                {
                    tenantId = tenant, productCode, featureCode, enabled = entitled, expiresAt = DateTimeOffset.UtcNow.AddMinutes(2)
                }));
            await upstream.StartAsync();
            await using var h = await IdentityHarness.CreateAsync();
            await using var app = await GrantedAppAsync(h, "--Commercial:Enabled=true", "--Commercial:DirectoryEnabled=true",
                "--Commercial:AllowLoopbackFixture=true", "--Commercial:BaseUrl="+upstream.Urls.Single(),
                "--Commercial:FeatureCode="+featureCode,"--Commercial:Mappings:0:TenantId="+tenant,
                "--Commercial:Mappings:0:OrganizationId="+org,"--Commercial:Mappings:0:WorkspaceId="+work,
                "--Commercial:Mappings:0:KeyFile="+key);
            using var client = AdminClient(h, app);
            var request = new {organizationName="Mapped",workspaceName="First",username="operator",displayName="Operator",
                password=Password,organizationId=org,workspaceId=work};
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync(Organizations,request)).StatusCode);
            foreign = false;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync(Organizations,request)).StatusCode);
            entitled = true;
            var created = await client.PostAsJsonAsync(Organizations,request);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.Equal(new RecordScope(org,work), await created.Content.ReadFromJsonAsync<RecordScope>());
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Organizations,request)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"{Organizations}/{org}/workspaces",
                new { workspaceName="Overwrite",workspaceId=work,username="other",displayName="Other",password=Password })).StatusCode);
        }
        finally { File.Delete(key); }
    }
}
