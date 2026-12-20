using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class R05ProvisioningTests
{
    [Fact]
    public async Task Host_can_provision_multiple_workspaces_and_organizations_without_broadening_application_access()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var identity=new PostgresLocalIdentity(h.Source,TimeProvider.System);
        var second=new RecordScope(h.Scope.OrganizationId,Guid.NewGuid());
        var third=new RecordScope(Guid.NewGuid(),Guid.NewGuid());
        await identity.ProvisionAsync(second,"Existing organization","Workshop East","east-admin","East Admin",IdentityHarness.AdminPassword);
        await identity.ProvisionAsync(third,"Separate organization","Workshop West","west-admin","West Admin",IdentityHarness.AdminPassword);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>identity.ProvisionAsync(second,"Existing organization","Overwrite","duplicate-admin","Duplicate",IdentityHarness.AdminPassword));
        using var east=new HttpClient{BaseAddress=h.Client.BaseAddress};
        using var west=new HttpClient{BaseAddress=h.Client.BaseAddress};
        async Task Login(HttpClient client,string username)
        {
            var response=await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username,password=IdentityHarness.AdminPassword});
            response.EnsureSuccessStatusCode();
            var token=(await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
        }
        await Login(east,"east-admin");await Login(west,"west-admin");
        var context=await east.GetFromJsonAsync<JsonElement>("/api/v1/workspace/context");
        Assert.Equal(second.WorkspaceId,context.GetProperty("workspaceId").GetGuid());
        Assert.Equal("Workshop East",context.GetProperty("workspaceName").GetString());
        var response=await east.PostAsJsonAsync("/api/v1/workspace/teams",new{code="TEAM",name="East only"});
        response.EnsureSuccessStatusCode();
        var id=(await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        foreach(var other in new[]{h.Client,west})
        {
            Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync("/api/v1/workspace/teams/"+id)).StatusCode);
            var list=await other.GetFromJsonAsync<JsonElement>("/api/v1/workspace/teams?workspaceId="+second.WorkspaceId);
            Assert.Equal(0,list.GetProperty("unfilteredCount").GetInt32());
            Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsJsonAsync("/api/v1/workspace/team-members",new{parentId=id,accountId=h.AdminId})).StatusCode);
        }
        var renamed=await east.PutAsJsonAsync("/api/v1/workspace/context",new{name="New name",version=context.GetProperty("version").GetGuid()});
        renamed.EnsureSuccessStatusCode();
        var updated=await east.GetFromJsonAsync<JsonElement>("/api/v1/workspace/context");
        Assert.Equal("New name",updated.GetProperty("workspaceName").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await east.PutAsJsonAsync("/api/v1/workspace/context",new{name="Stale",version=context.GetProperty("version").GetGuid()})).StatusCode);
    }
}
