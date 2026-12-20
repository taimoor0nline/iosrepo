using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class R09EquipmentProfileTests
{
    const string Root="/api/v1/equipment-profiles";
    [Fact]
    public async Task Approved_revisions_preserve_machine_identity_and_are_immutable_and_scoped()
    {
        await using var f=await Fixture.CreateAsync();
        var asset=await f.Asset(await f.Site("PROFILE-SITE"),"PROFILE-ASSET");
        object Draft(Guid assetId,int revision=1)=>new { assetId,revision,name="Pump profile",manufacturer="Fixture Maker",model="P01",documentReference="SOP-001" };
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(Root)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.PostAsJsonAsync(Root,Draft(Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(Root,Draft(asset,0))).StatusCode);
        var draft=await Read(await f.H.Client.PostAsJsonAsync(Root,Draft(asset)));
        var id=draft.GetProperty("id").GetGuid(); var version=draft.GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Root,Draft(asset))).StatusCode);
        object Edit(Guid v)=>new { version=v,name="Updated pump",manufacturer="Fixture Maker",model="P02",documentReference="SOP-002" };
        var edited=await Read(await f.H.Client.PutAsJsonAsync(Root+"/"+id,Edit(version)));
        var current=edited.GetProperty("version").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(Root+"/"+id,Edit(version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(Root+"/"+id+"/approve",new { version=current,approvalReference="" })).StatusCode);
        var approved=await Read(await f.H.Client.PostAsJsonAsync(Root+"/"+id+"/approve",new { version=current, approvalReference="LAB-REVIEW-001" }));
        var approvedVersion=approved.GetProperty("version").GetGuid();
        var row=await Read(await f.H.Client.GetAsync(Root+"/"+id));
        Assert.Equal("approved",row.GetProperty("lifecycle").GetString());
        Assert.Equal(approvedVersion,row.GetProperty("approvedRevision").GetGuid());
        Assert.Equal(f.H.AdminId,row.GetProperty("approvedBy").GetGuid());
        Assert.Equal("P02",row.GetProperty("model").GetString());
        Assert.Equal("SOP-002",row.GetProperty("documentReference").GetString());
        await using(var tamper=f.H.Source.CreateCommand("UPDATE equipment_profiles SET model='TAMPERED' WHERE id=@id"))
        {
            tamper.Parameters.AddWithValue("id",id);
            Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation,(await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>tamper.ExecuteNonQueryAsync())).SqlState);
        }
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PutAsJsonAsync(Root+"/"+id,Edit(approvedVersion))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Root+"/"+id+"/approve",new { version=approvedVersion,approvalReference="NEW" })).StatusCode);
        Assert.Equal(1,(await Read(await f.H.Client.GetAsync(Root+"?search=P02&status=approved&sortBy=revision&createdBy="+f.H.AdminId))).GetProperty("totalCount").GetInt32());
        var provision=new Robotics.Infrastructure.Identity.PostgresLocalIdentity(f.H.Source,TimeProvider.System);
        await provision.ProvisionAsync(new(f.H.Scope.OrganizationId,Guid.NewGuid()),"Organization","Other workspace","profile-other","Other administrator",IdentityHarness.AdminPassword);
        using var other=new HttpClient { BaseAddress=f.H.Client.BaseAddress };
        var login=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="profile-other",password=IdentityHarness.AdminPassword}));
        other.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(Root+"/"+id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsJsonAsync(Root+"/"+id+"/retire",new {version=approvedVersion})).StatusCode);
        var role=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/roles",new {name="Profile viewer",permissions=new[]{"registry.read"}}));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/identity/users",new {username="profile-viewer",displayName="Viewer",password=IdentityHarness.AdminPassword,roleId=role.GetProperty("id").GetGuid()}));
        using var viewer=new HttpClient { BaseAddress=f.H.Client.BaseAddress };
        var vlogin=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="profile-viewer",password=IdentityHarness.AdminPassword}));
        viewer.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",vlogin.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK,(await viewer.GetAsync(Root+"/"+id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await viewer.PostAsJsonAsync(Root+"/"+id+"/retire",new {version=approvedVersion})).StatusCode);
        var target=await f.Asset(await f.Site("TEMPLATE-SITE"),"TEMPLATE-ASSET");
        var reuse=new {version=approvedVersion,assetId=target,revision=1,compatibilityReference="OEM-COMPAT-01"};
        Assert.Equal(HttpStatusCode.Forbidden,(await viewer.PostAsJsonAsync(Root+"/"+id+"/reuse",reuse)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await other.PostAsJsonAsync(Root+"/"+id+"/reuse",reuse)).StatusCode);
        var copied=await Read(await f.H.Client.PostAsJsonAsync(Root+"/"+id+"/reuse",reuse));
        var copy=await Read(await f.H.Client.GetAsync(Root+"/"+copied.GetProperty("id").GetGuid()));
        Assert.Equal("draft",copy.GetProperty("lifecycle").GetString());
        Assert.Equal(id,copy.GetProperty("copiedFromId").GetGuid());
        Assert.Equal("OEM-COMPAT-01",copy.GetProperty("compatibilityReference").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null,copy.GetProperty("approvedRevision").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Root+"/"+id+"/reuse",reuse)).StatusCode);
        await Read(await f.H.Client.PostAsJsonAsync(Root+"/"+id+"/retire",new {version=approvedVersion}));
        var retired=await Read(await f.H.Client.GetAsync(Root+"/"+id));
        Assert.Equal("retired",retired.GetProperty("lifecycle").GetString());
        Assert.Equal(approvedVersion,retired.GetProperty("approvedRevision").GetGuid());
        Assert.Equal("LAB-REVIEW-001",retired.GetProperty("approvalReference").GetString());
        await Read(await f.H.Client.PostAsJsonAsync(Root,Draft(asset,2)));
        await using(var audit=f.H.Source.CreateCommand("SELECT count(*) FROM identity_events WHERE target_id=@id AND action LIKE 'equipment-profile.%'"))
        {
            audit.Parameters.AddWithValue("id",id);
            Assert.Equal(4L,(long)(await audit.ExecuteScalarAsync())!);
        }
    }
}
