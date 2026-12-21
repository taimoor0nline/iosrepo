using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT29AssetScopeTests
{
    private const string Workspace = "/api/v1/workspace/";
    private const string Accounts = Workspace + "partner-accounts";
    private const string Grants = Workspace + "partner-sites";
    private const string Assets = "/api/v1/assets/";

    private static async Task<JsonElement> Read(HttpResponseMessage response) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<Guid> Create(HttpClient client, string url, object input) =>
        (await Read(await client.PostAsJsonAsync(url, input))).GetProperty("id").GetGuid();

    private static Task<Guid> Asset(HttpClient client, Guid siteId, string code) =>
        Create(client, Assets, new { siteId, code, name = code, status = "planned" });

    [Fact]
    public async Task Restricting_a_signed_in_admin_limits_lists_details_and_related_reads_immediately()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var siteId = await Create(h.Client, Workspace + "sites", new { code = "A", name = "Site A" });
        var other = await Create(h.Client, Workspace + "sites", new { code = "B", name = "Site B" });
        var hidden = await Asset(h.Client, siteId, "A-HIDDEN");
        var allowed = await Asset(h.Client, siteId, "Z-VISIBLE");
        var offSite = await Asset(h.Client, other, "OTHER");
        var accountId = await Create(h.Client, "/api/v1/identity/users",
            new CreateUser("inspector", "Inspector", IdentityHarness.AdminPassword, h.AdminRoleId));
        using var reader = new HttpClient { BaseAddress = h.Client.BaseAddress };
        var session = await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new { username = "inspector", password = IdentityHarness.AdminPassword }));
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(Assets + hidden)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync(Accounts, new { accountId })).StatusCode);
        var parentId = await Create(h.Client, Accounts, new { accountId, internalAccount = true });
        var person = await Read(await h.Client.GetAsync(Accounts + "/" + parentId));
        Assert.Equal("Internal staff", person.GetProperty("parentName").GetString());
        var me = await Read(await reader.GetAsync("/api/v1/identity/me"));
        Assert.True(me.GetProperty("isPartner").GetBoolean());
        Assert.Equal(Permissions.RegistryRead, Assert.Single(me.GetProperty("permissions").EnumerateArray()).GetString());
        Assert.Equal(0, (await Read(await reader.GetAsync(Assets))).GetProperty("unfilteredCount").GetInt32());

        var picker = Workspace + "site-assets?siteId=" + siteId;
        var available = await Read(await h.Client.GetAsync(picker + "&search=VISIBLE"));
        Assert.Equal(2, available.GetProperty("unfilteredCount").GetInt32());
        Assert.Equal(allowed, Assert.Single(available.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.GetAsync(Workspace + "site-assets")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync(Workspace + "site-assets", new { })).StatusCode);
        var id = await Create(h.Client, Grants, new { parentId, siteId, restrictAssets = true, assetIds = new[] { allowed } });
        var detail = await Read(await h.Client.GetAsync(Grants + "/" + id));
        Assert.Equal("Inspector (inspector)", detail.GetProperty("parentName").GetString());
        Assert.Equal(allowed, Assert.Single(detail.GetProperty("assetIds").EnumerateArray()).GetGuid());
        for (var i=0; i<10; ++i) await Asset(h.Client, siteId, $"B-HIDDEN-{i}");
        var list = await Read(await reader.GetAsync(Assets + "?pageSize=10&sortBy=code"));
        Assert.Equal(1, list.GetProperty("unfilteredCount").GetInt32());
        Assert.Equal(allowed, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(0, (await Read(await reader.GetAsync(Assets + "?search=HIDDEN"))).GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(Assets + allowed)).StatusCode);
        foreach (var item in new[] { hidden, offSite, await Asset(h.Client, siteId, "NEW") })
            Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(Assets + item)).StatusCode);
        foreach (var url in new[] { picker, Grants, "/api/v1/equipment-profiles/", "/api/v1/observations/",
                     "/api/v1/integrations/handoff/assets/" + allowed, "/api/v1/identity/users" })
            Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(Assets, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync(Grants + "/" + id + "?version=" + detail.GetProperty("version").GetGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(Assets + allowed)).StatusCode);
        await using var audit = h.Source.CreateCommand("""
            SELECT count(*) FROM identity_events
            WHERE target_id=@grant AND actor_id=@actor AND action IN ('grant.assets.created','grant.revoked')
            """);
        audit.Parameters.AddWithValue("grant", id);
        audit.Parameters.AddWithValue("actor", h.AdminId);
        Assert.Equal(2L, await audit.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Grant_edits_require_version_an_explicit_mode_and_assets_from_the_assigned_site()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var siteId = await Create(h.Client, Workspace + "sites", new { code = "A", name = "Site A" });
        var other = await Create(h.Client, Workspace + "sites", new { code = "B", name = "Site B" });
        var item = await Asset(h.Client, siteId, "A-PUMP");
        var offSite = await Asset(h.Client, other, "B-PUMP");
        var accountId = await Create(h.Client, "/api/v1/identity/users",
            new CreateUser("vendor", "Vendor", IdentityHarness.AdminPassword, h.AdminRoleId));
        var company = await Create(h.Client, Workspace + "partners", new { code = "P", name = "Vendor" });
        var parentId = await Create(h.Client, Accounts, new { accountId, parentId = company });
        var session = await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new { username = "vendor", password = IdentityHarness.AdminPassword }));
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        foreach (var invalid in new[] { new[] { offSite }, new[] { item, Guid.NewGuid() } })
            Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync(Grants,
                new { parentId, siteId, restrictAssets = true, assetIds = invalid })).StatusCode);
        foreach (var invalid in new object[] {
            new { parentId, siteId, restrictAssets = true },
            new { parentId, siteId, restrictAssets = true, assetIds = new[] { item, item } },
            new { parentId, siteId, restrictAssets = false, assetIds = new[] { item } },
            new { parentId, siteId, assetIds = Array.Empty<Guid>() } })
            Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PostAsJsonAsync(Grants, invalid)).StatusCode);
        var legacy = await Read(await h.Client.PostAsJsonAsync(Grants, new { parentId, siteId }));
        var grant = Grants + "/" + legacy.GetProperty("id").GetGuid();
        var version = legacy.GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync(Assets + item)).StatusCode);
        var empty = new { parentId, siteId, version, restrictAssets = true, assetIds = Array.Empty<Guid>() };
        var updated = await Read(await h.Client.PutAsJsonAsync(grant, empty));
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(grant, empty)).StatusCode);
        version = updated.GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PutAsJsonAsync(grant, new { parentId, siteId, version })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.PutAsJsonAsync(grant,
            new { parentId, siteId = other, version, restrictAssets = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Anonymous.GetAsync(Assets + item)).StatusCode);
        Assert.Equal(0, (await Read(await h.Anonymous.GetAsync(Assets))).GetProperty("unfilteredCount").GetInt32());
        await Read(await h.Client.PutAsJsonAsync(grant, new { parentId, siteId, version, restrictAssets = false }));
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync(Assets + item)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Anonymous.GetAsync(Assets + offSite)).StatusCode);
    }

    [Fact]
    public async Task Restriction_revokes_an_active_workspace_link_and_overrides_supplemental_role_privileges()
    {
        const string access = "/api/v1/identity/workspaces";
        const string remotePassword = "Different workspace password 731";
        await using var h = await IdentityHarness.CreateAsync();
        var role = await Create(h.Client, "/api/v1/identity/roles",
            new CreateRole("Scoped inspector", [Permissions.RegistryRead]));
        var accountId = await Create(h.Client, "/api/v1/identity/users",
            new CreateUser("linked-person", "Linked Inspector", IdentityHarness.AdminPassword, role, [h.AdminRoleId]));
        var identity = new PostgresLocalIdentity(h.Source, TimeProvider.System);
        await identity.ProvisionAsync(new RecordScope(Guid.NewGuid(), Guid.NewGuid()), "Other org", "Other workspace",
            "remote-admin", "Remote admin", remotePassword);
        using var remote = new HttpClient { BaseAddress = h.Client.BaseAddress };
        remote.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await identity.SignInAsync("remote-admin", remotePassword))!.Token);
        var foreignSite = await Create(remote, Workspace + "sites", new { code = "S", name = "Another workspace" });
        var foreignAsset = await Asset(remote, foreignSite, "PUMP");
        var credentials = new LinkWorkspaceRequest(remotePassword, "linked-person", IdentityHarness.AdminPassword);
        Assert.Equal(HttpStatusCode.NoContent, (await remote.PostAsJsonAsync(access + "/link", credentials)).StatusCode);
        var menu = await remote.GetFromJsonAsync<WorkspaceAccessList>(access);
        var link = Assert.Single(menu!.Items, item => !item.Home);
        var session = await Read(await remote.PostAsJsonAsync(access + "/switch", new { link.Id }));
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await h.Anonymous.GetAsync("/api/v1/identity/users")).StatusCode);

        var parentId = await Create(h.Client, Accounts, new { accountId, internalAccount = true });
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Assets)).StatusCode);
        h.Anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await identity.SignInAsync("linked-person", IdentityHarness.AdminPassword))!.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Anonymous.GetAsync("/api/v1/identity/users")).StatusCode);
        Assert.False((await h.Anonymous.GetFromJsonAsync<WorkspaceAccessList>(access))!.CanLink);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync(Grants,
            new { parentId, siteId = foreignSite })).StatusCode);
        var siteId = await Create(h.Client, Workspace + "sites", new { code = "S", name = "This workspace" });
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync(Grants,
            new { parentId, siteId, restrictAssets = true, assetIds = new[] { foreignAsset } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Anonymous.GetAsync(Assets + foreignAsset)).StatusCode);
    }
}
