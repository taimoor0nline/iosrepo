using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class INT44WorkspaceHealthTests
{
    [Fact]
    public async Task Health_shows_current_workspace_gateway_inventory_and_never_exposes_credentials()
    {
        await using var h=await IdentityHarness.CreateAsync(false);
        const string path="/api/v1/workspace/health-summary";
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(path)).StatusCode);
        var initial=await h.Client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(0,initial.GetProperty("registeredGateways").GetInt64());
        Assert.Equal(h.Scope.WorkspaceId,initial.GetProperty("workspaceId").GetGuid());
        var other=new Robotics.Domain.Records.RecordScope(Guid.NewGuid(),Guid.NewGuid());
        await new PostgresLocalIdentity(h.Source,TimeProvider.System).ProvisionAsync(other,"Other","Other","other-admin","Other",IdentityHarness.AdminPassword);
        using var client=new HttpClient{BaseAddress=h.Client.BaseAddress};
        var login=await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="other-admin",password=IdentityHarness.AdminPassword});
        client.DefaultRequestHeaders.Authorization=new("Bearer",(await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        var remote=await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(other.WorkspaceId,remote.GetProperty("workspaceId").GetGuid());
        Assert.Equal(0,remote.GetProperty("registeredGateways").GetInt64());
        Assert.DoesNotContain("digest",initial.GetRawText(),StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(other.WorkspaceId.ToString(),initial.GetRawText());
    }
}
