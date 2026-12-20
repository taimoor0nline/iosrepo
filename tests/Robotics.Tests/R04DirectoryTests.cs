using System.Net;
using System.Net.Http.Json;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Xunit;
namespace Robotics.Tests;
public sealed class R04DirectoryTests
{
    [Fact]
    public async Task HistoricalActorSearchAndBatchLookupRetainRetiredUser()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var response=await h.Client.PostAsJsonAsync("/api/v1/identity/users",new CreateUser("retired","Retired Worker",
            IdentityHarness.AdminPassword,h.AdminRoleId));
        var saved=(await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        Assert.Equal(HttpStatusCode.NoContent,(await h.Client.DeleteAsync("/api/v1/identity/users/"+saved.Id+"?version="+saved.Version)).StatusCode);
        var actors=await h.Client.GetFromJsonAsync<PageResult<ActorDirectoryEntry>>("/api/v1/identity/actors?search=retired");
        Assert.Equal(saved.Id,Assert.Single(actors!.Items).Id);
        var names=await h.Client.GetFromJsonAsync<ActorDirectoryEntry[]>("/api/v1/identity/actor-names?id="+saved.Id+"&id="+Guid.NewGuid());
        Assert.Equal("Retired Worker",Assert.Single(names!).DisplayName);
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync("/api/v1/identity/actors")).StatusCode);
    }

    [Fact]
    public async Task UnlockRequiresCurrentVersionAndClearsLock()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var response=await h.Client.PostAsJsonAsync("/api/v1/identity/users",new CreateUser("locked","Locked Worker",
            IdentityHarness.AdminPassword,h.AdminRoleId));
        var user=(await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        for(var i=0;i<5;i++) await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="locked",password="wrong"});
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="locked",password=IdentityHarness.AdminPassword})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PostAsJsonAsync("/api/v1/identity/users/"+user.Id+"/unlock",new RotateServiceCredential(Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await h.Client.PostAsJsonAsync("/api/v1/identity/users/"+user.Id+"/unlock",new RotateServiceCredential(user.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="locked",password=IdentityHarness.AdminPassword})).StatusCode);
    }
}
