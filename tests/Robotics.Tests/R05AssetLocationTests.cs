using System.Net;
using System.Net.Http.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R05AssetLocationTests
{
    [Fact]
    public async Task Location_assignment_is_same_site_versioned_and_prevents_deleting_assigned_location()
    {
        await using var f=await Fixture.CreateAsync();
        const string locations="/api/v1/workspace/locations";
        var site=await f.Site("MAIN");var other=await f.Site("OTHER");
        var location=await Read(await f.H.Client.PostAsJsonAsync(locations,new {code="BAY1",name="Bay 1",parentId=site}));
        var outside=await Read(await f.H.Client.PostAsJsonAsync(locations,new {code="BAY2",name="Bay 2",parentId=other}));
        var asset=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/assets",new {code="A",name="Asset",siteId=site,status="planned"}));
        var id=asset.GetProperty("id").GetGuid();var version=asset.GetProperty("version").GetGuid();
        var locationId=location.GetProperty("id").GetGuid();
        var route=$"/api/v1/assets/{id}/location";
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PutAsJsonAsync(route,new {version,locationId})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.PutAsJsonAsync(route,new {version,locationId=outside.GetProperty("id").GetGuid()})).StatusCode);
        var matches=await Read(await f.H.Client.GetAsync(locations+"?siteId="+site));
        Assert.Equal(1,matches.GetProperty("totalCount").GetInt32());
        Assert.Equal(locationId,matches.GetProperty("items")[0].GetProperty("id").GetGuid());
        var updated=await Read(await f.H.Client.PutAsJsonAsync(route,new {version,locationId}));
        var detail=await Read(await f.H.Client.GetAsync("/api/v1/assets/"+id));
        Assert.Equal(locationId,detail.GetProperty("locationId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(route,new {version,locationId=(Guid?)null})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.DeleteAsync(locations+"/"+locationId+"?version="+location.GetProperty("version").GetGuid())).StatusCode);
        await Read(await f.H.Client.PutAsJsonAsync(route,new {version=updated.GetProperty("version").GetGuid(),locationId=(Guid?)null}));
        Assert.Equal(System.Text.Json.JsonValueKind.Null,(await Read(await f.H.Client.GetAsync("/api/v1/assets/"+id))).GetProperty("locationId").ValueKind);
    }
}
