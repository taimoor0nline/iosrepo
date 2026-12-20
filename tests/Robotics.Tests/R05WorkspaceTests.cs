using Xunit;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Npgsql;

namespace Robotics.Tests;

public sealed class R05WorkspaceTests
{
    private const string Root = "/api/v1/workspace";
    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task<JsonElement> Create(HttpClient client, string resource, object body)
    {
        var response = await client.PostAsJsonAsync(Root + "/" + resource, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read(response);
    }

    [Fact]
    public async Task Catalog_crud_filters_versions_and_scope_come_from_verified_workspace()
    {
        await using var h = await IdentityHarness.CreateAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await h.Anonymous.GetAsync(Root + "/teams")).StatusCode);
        var context = await Read(await h.Client.GetAsync(Root + "/context"));
        Assert.Equal(h.Scope.OrganizationId, context.GetProperty("organizationId").GetGuid());
        Assert.Equal(h.Scope.WorkspaceId, context.GetProperty("workspaceId").GetGuid());
        var created = await Create(h.Client, "teams", new { code = "ENG", name = "Engineering", organizationId = Guid.NewGuid(), workspaceId = Guid.NewGuid() });
        var id = created.GetProperty("id").GetGuid();
        var detail = await Read(await h.Client.GetAsync(Root + "/teams/" + id));
        Assert.Equal(h.AdminId, detail.GetProperty("createdBy").GetGuid());
        Assert.Equal("Engineering", detail.GetProperty("name").GetString());
        var version = detail.GetProperty("version").GetGuid();
        await Create(h.Client, "teams", new { code = "OPS", name = "Operations" });
        var list = await Read(await h.Client.GetAsync(Root + "/teams?search=eng&sortBy=name&createdBy=" + h.AdminId + "&pageSize=10"));
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, list.GetProperty("unfilteredCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Client.GetAsync(Root + "/teams?sortBy=unsafe")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync(Root + "/teams", new { code = "ENG", name = "Duplicate" })).StatusCode);
        var edited = await Read(await h.Client.PutAsJsonAsync(Root + "/teams/" + id, new { code = "ENG", name = "Engineering and Design", version }));
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PutAsJsonAsync(Root + "/teams/" + id, new { code = "ENG", name = "Stale", version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync(Root + "/teams/" + Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync(Root + "/teams/" + id + "?version=" + edited.GetProperty("version").GetGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.GetAsync(Root + "/teams/" + id)).StatusCode);
    }

    [Fact]
    public async Task Sites_customers_locations_and_team_members_are_referentially_scoped()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var customer = await Create(h.Client, "customers", new { code = "C1", name = "Customer" });
        var customerId = customer.GetProperty("id").GetGuid();
        var site = await Create(h.Client, "sites", new { code = "S1", name = "Site Alpha", parentId = customerId });
        var siteId = site.GetProperty("id").GetGuid();
        var location = await Create(h.Client, "locations", new { code = "L1", name = "Workshop", parentId = siteId });
        var locationId = location.GetProperty("id").GetGuid();
        var locationDetails = await Read(await h.Client.GetAsync(Root + "/locations/" + locationId));
        Assert.Equal(siteId, locationDetails.GetProperty("parentId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await h.Client.PostAsJsonAsync(Root + "/locations", new { code = "L2", name = "Invalid", parentId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.DeleteAsync(Root + "/sites/" + siteId + "?version=" + site.GetProperty("version").GetGuid())).StatusCode);
        var team = await Create(h.Client, "teams", new { code = "TEAM", name = "Operations" });
        var member = await Create(h.Client, "team-members", new { parentId = team.GetProperty("id").GetGuid(), accountId = h.AdminId });
        var members = await Read(await h.Client.GetAsync(Root + "/team-members?search=Operations"));
        Assert.Equal(1, members.GetProperty("totalCount").GetInt32());
        Assert.Equal(h.AdminId, members.GetProperty("items")[0].GetProperty("accountId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.PostAsJsonAsync(Root + "/team-members", new { parentId = team.GetProperty("id").GetGuid(), accountId = h.AdminId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync(Root + "/team-members/" + member.GetProperty("id").GetGuid() + "?version=" + member.GetProperty("version").GetGuid())).StatusCode);
    }

    [Fact]
    public async Task Service_partner_site_grants_limit_counts_details_and_privilege_even_after_grant_removal()
    {
        await using var h = await IdentityHarness.CreateAsync();
        var one = await Create(h.Client, "sites", new { code = "A", name = "Allowed" });
        var two = await Create(h.Client, "sites", new { code = "B", name = "Hidden" });
        var site1 = one.GetProperty("id").GetGuid();
        var site2 = two.GetProperty("id").GetGuid();
        var asset1 = Guid.NewGuid();
        var asset2 = Guid.NewGuid();
        await using (var seed = h.Source.CreateCommand("""
            INSERT INTO assets(id,organization_id,workspace_id,site_id,code,name,status,created_by,updated_by,created_at,updated_at,version)
            VALUES (@a1,@org,@work,@s1,'A','Allowed asset',0,@actor,@actor,now(),now(),gen_random_uuid()),
                   (@a2,@org,@work,@s2,'B','Hidden asset',0,@actor,@actor,now(),now(),gen_random_uuid())
            """))
        {
            seed.Parameters.AddWithValue("org", h.Scope.OrganizationId); seed.Parameters.AddWithValue("work", h.Scope.WorkspaceId);
            seed.Parameters.AddWithValue("a1", asset1); seed.Parameters.AddWithValue("a2", asset2);
            seed.Parameters.AddWithValue("s1", site1); seed.Parameters.AddWithValue("s2", site2);
            seed.Parameters.AddWithValue("actor", h.AdminId);
            await seed.ExecuteNonQueryAsync();
        }
        var user = await Read(await h.Client.PostAsJsonAsync("/api/v1/identity/users",
            new CreateUser("partner-person", "Partner Person", IdentityHarness.AdminPassword, h.AdminRoleId)));
        var userId = user.GetProperty("id").GetGuid();
        var partner = await Create(h.Client, "partners", new { code = "P", name = "Service company" });
        var partnerAccount = await Create(h.Client, "partner-accounts", new { parentId = partner.GetProperty("id").GetGuid(), accountId = userId });
        var grant = await Create(h.Client, "partner-sites", new { parentId = partnerAccount.GetProperty("id").GetGuid(), siteId = site1 });
        using var partnerClient = new HttpClient { BaseAddress = h.Client.BaseAddress };
        var session = await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login", new { username = "partner-person", password = IdentityHarness.AdminPassword }));
        partnerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        var assets = await Read(await partnerClient.GetAsync("/api/v1/assets/"));
        Assert.Equal(1, assets.GetProperty("unfilteredCount").GetInt32());
        Assert.Equal(asset1, assets.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await partnerClient.GetAsync("/api/v1/assets/" + asset2)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await partnerClient.GetAsync("/api/v1/identity/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await partnerClient.GetAsync(Root + "/partners")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await partnerClient.GetAsync("/api/v1/identity/actors")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Client.DeleteAsync(Root + "/partner-sites/" + grant.GetProperty("id").GetGuid() + "?version=" + grant.GetProperty("version").GetGuid())).StatusCode);
        var empty = await Read(await partnerClient.GetAsync("/api/v1/assets/"));
        Assert.Equal(0, empty.GetProperty("unfilteredCount").GetInt32());
        // Removing the classification would re-expand access; require disabling the account first.
        Assert.Equal(HttpStatusCode.Conflict, (await h.Client.DeleteAsync(Root + "/partner-accounts/" + partnerAccount.GetProperty("id").GetGuid() + "?version=" + partnerAccount.GetProperty("version").GetGuid())).StatusCode);
    }
}
