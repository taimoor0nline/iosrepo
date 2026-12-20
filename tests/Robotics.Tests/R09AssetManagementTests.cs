using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class R09AssetManagementTests
{
    const string Assets="/api/v1/assets";
    [Fact]
    public async Task Human_administrator_manages_assets_with_audit_scope_and_optimistic_versions()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("WORKSHOP");
        object Create(Guid siteId,string code="MOTOR-1")=>new {siteId,code,name="  Motor A  ",status="planned",createdBy=Guid.NewGuid()};
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.PostAsJsonAsync(Assets,Create(site))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.PostAsJsonAsync(Assets,Create(Guid.NewGuid()))).StatusCode);
        var saved=await Read(await f.H.Client.PostAsJsonAsync(Assets,Create(site)));
        var id=saved.GetProperty("id").GetGuid(); var version=saved.GetProperty("version").GetGuid();
        var detail=await Read(await f.H.Client.GetAsync(Assets+"/"+id));
        Assert.Equal("Motor A",detail.GetProperty("name").GetString());
        Assert.Equal(f.H.AdminId,detail.GetProperty("createdBy").GetGuid());
        Assert.Equal("planned",detail.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Assets,Create(site))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PutAsJsonAsync(Assets+"/"+id,new {name="Motor",status="commissioned",version})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(Assets+"/"+id,new {name="Motor",status="active",version=Guid.NewGuid()})).StatusCode);
        var changed=await Read(await f.H.Client.PutAsJsonAsync(Assets+"/"+id,new {name="Motor B",status="active",version}));
        var latest=await Read(await f.H.Client.GetAsync(Assets+"/"+id));
        Assert.Equal("Motor B",latest.GetProperty("name").GetString());
        Assert.Equal("active",latest.GetProperty("status").GetString());
        Assert.Equal(detail.GetProperty("createdAt").GetString(),latest.GetProperty("createdAt").GetString());
        Assert.NotEqual(version,changed.GetProperty("version").GetGuid());
        using var viewer=new HttpClient { BaseAddress=f.H.Client.BaseAddress };
        var role=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/roles",new {name="Asset viewer",permissions=new[]{"registry.read"}}));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/users",new {username="viewer",displayName="Viewer",password=IdentityHarness.AdminPassword,roleId=role.GetProperty("id").GetGuid()}));
        var viewerSession=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="viewer",password=IdentityHarness.AdminPassword}));
        viewer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",viewerSession.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK,(await viewer.GetAsync(Assets+"/"+id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await viewer.PostAsJsonAsync(Assets,Create(site,"DENIED"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await viewer.PutAsJsonAsync(Assets+"/"+id,new {name="Denied",status="active",version=changed.GetProperty("version").GetGuid()})).StatusCode);
        var provision=new Robotics.Infrastructure.Identity.PostgresLocalIdentity(f.H.Source,TimeProvider.System);
        var outside=new Robotics.Domain.Records.RecordScope(f.H.Scope.OrganizationId,Guid.NewGuid());
        await provision.ProvisionAsync(outside,"Organization","Other workspace","outside-admin","Outside administrator",IdentityHarness.AdminPassword);
        using var otherClient=new HttpClient { BaseAddress=f.H.Client.BaseAddress };
        var session=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="outside-admin",password=IdentityHarness.AdminPassword}));
        otherClient.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.PostAsJsonAsync(Assets,Create(site,"OTHER-Asset"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.PostAsJsonAsync(Assets+"/"+id+"/archive",new {version=changed.GetProperty("version").GetGuid()})).StatusCode);
        var gateway=await f.Gateway(site,"G");
        var mapping=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(id,gateway.Id)));
        await Read(await f.H.Client.PostAsJsonAsync(Assets+"/"+id+"/archive",new {version=changed.GetProperty("version").GetGuid()}));
        latest=await Read(await f.H.Client.GetAsync(Assets+"/"+id));
        Assert.Equal("inactive",latest.GetProperty("status").GetString());
        Assert.Equal(1,(await Read(await f.H.Client.GetAsync(Assets+"?status=inactive&search=MOTOR-1"))).GetProperty("totalCount").GetInt32());
        Assert.Equal(mapping.GetProperty("id").GetGuid(),(await Read(await f.H.Client.GetAsync(Channels+"/"+mapping.GetProperty("id").GetGuid()))).GetProperty("id").GetGuid());
        await using var audit=f.H.Source.CreateCommand("SELECT count(*) FROM registry_audit_events WHERE target_id=@id AND target_type='AssetRecord'");
        audit.Parameters.AddWithValue("id",id);
        Assert.Equal(3L,(long)(await audit.ExecuteScalarAsync())!);
    }
}
