using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Assets;
using Robotics.Infrastructure.Identity;
using Xunit;
using static Robotics.Tests.R07ChannelTests;
namespace Robotics.Tests;

public class INT18OemRegistryTests
{
    private static readonly OemField Rating = new("shaft.rating","Speed","number","9007199254740993.05","rpm");
    private static readonly OemSignal Signal = new("oil","درجة حرارة","vendor.bus","Sensor A","°C","{\"register\":32,\"scale\":0.001}");
    private static Guid Id(JsonElement row)=>row.GetProperty("id").GetGuid();
    private static Guid Version(JsonElement row)=>row.GetProperty("version").GetGuid();
    private static OemChange Draft(Guid revision)=>new(revision,null,"save","Manual 4",
        [Rating,new("active","Enabled","boolean","false",null),new("shape","Shape","json","{\"axes\":[1,2,3]}",null)],[Signal]);

    [Fact]
    public void Custom_fields_require_consistent_types_and_unambiguous_non_secret_keys()
    {
        var input=Draft(Guid.NewGuid());
        var valid=OemRules.Validate(input);
        Assert.Equal(Rating.Value,valid.Parameters![0].Value);
        foreach(var update in new[]{
            input with {Parameters=[Rating with {Key="Oil"}]},
            input with {Parameters=[Rating with {Key="access_token"}]},
            input with {Parameters=[Rating with {Value="2m"}]},
            input with {Signals=[Signal with {Settings="{\"x\":1,\"x\":2}"}]},
            input with {Signals=[Signal with {Settings="{\"x\":[{\"Private-Key\":\"hidden\"}]}"}]},
            input with {Parameters=[Rating with {Type="boolean",Value="yes"}]},
            input with {Parameters=[Rating with {Type="text",Value=new string('x',4097)}]},
            input with {Parameters=[],Signals=[]},input with {Action="approve"},input with {Action="write"},
            input with {Parameters=Enumerable.Range(0,128).Select(i=>new OemField("k"+i,"Large","text",new string('x',600),null)).ToArray()}
        }) Assert.ThrowsAny<ArgumentException>(()=>OemRules.Validate(update));
    }

    [Fact]
    public async Task Scoped_configurations_are_reviewed_versioned_and_exported_only_while_current()
    {
        await using var fixture=await Fixture.CreateAsync();
        var h=fixture.H;
        var owner=h.Client;
        var asset=await fixture.Asset(await fixture.Site("OEM-SITE"),"MACHINE");
        const string root="/api/v1/equipment-profiles";
        var profile=await Read(await owner.PostAsJsonAsync(root,new{
            assetId=asset,revision=1,name="Generic",manufacturer="Independent",model="Series 42",documentReference="DOC"}));
        var path=$"{root}/{Id(profile)}";
        var config=path+"/oem";
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync(config)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync(config,Draft(Guid.NewGuid()))).StatusCode);
        var approved=await Read(await owner.PostAsJsonAsync(path+"/approve",new{version=Version(profile),approvalReference="PROFILE"}));
        var input=Draft(Version(approved));
        var initial=await Read(await owner.GetAsync(config));
        Assert.Equal(JsonValueKind.Null,initial.GetProperty("version").ValueKind);
        var races=await Task.WhenAll(owner.PostAsJsonAsync(config,input),owner.PostAsJsonAsync(config,input));
        var save=await Read(Assert.Single(races,r=>r.IsSuccessStatusCode));
        Assert.Single(races,r=>r.StatusCode==HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(config+"/export")).StatusCode);
        var approve=new OemChange(Version(approved),Version(save),"approve","Approval");
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync(config,approve)).StatusCode);
        await Read(await owner.PostAsJsonAsync("/api/v1/identity/users",new{
            username="oem-review",displayName="Reviewer",password=IdentityHarness.AdminPassword,roleId=h.AdminRoleId}));
        async Task<HttpClient> Login(string username)
        {
            var login=await Read(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username,password=IdentityHarness.AdminPassword}));
            var c=new HttpClient{BaseAddress=owner.BaseAddress};
            c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",login.GetProperty("token").GetString());
            return c;
        }
        using var reviewer=await Login("oem-review");
        var first=await Read(await reviewer.PostAsJsonAsync(config,approve));
        var export=await Read(await owner.GetAsync(config+"/export"));
        Assert.Equal(Rating.Value,export.GetProperty("parameters")[0].GetProperty("value").GetString());
        Assert.Equal(Signal.Settings,export.GetProperty("signals")[0].GetProperty("settings").GetString());
        Assert.True(export.GetProperty("readOnly").GetBoolean());
        var pending=await Read(await owner.PostAsJsonAsync(config,input with{Version=Version(first)}));
        Assert.Equal(1,(await Read(await owner.GetAsync(config+"/export"))).GetProperty("revision").GetInt32());
        var discard=await Read(await owner.PostAsJsonAsync(config,approve with{Version=Version(pending),Action="discard"}));
        var next=await Read(await owner.PostAsJsonAsync(config,input with{Version=Version(discard)}));
        var second=await Read(await reviewer.PostAsJsonAsync(config,approve with{Version=Version(next)}));
        var state=await Read(await reviewer.GetAsync(config));
        Assert.Equal(3,state.GetProperty("active").GetProperty("revision").GetInt32());
        Assert.Equal(2,state.GetProperty("history").GetArrayLength());
        await new PostgresLocalIdentity(h.Source,TimeProvider.System).ProvisionAsync(
            new(h.Scope.OrganizationId,Guid.NewGuid()),"Organization","Other","oem-other","Other",IdentityHarness.AdminPassword);
        using var outsider=await Login("oem-other");
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(config+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsJsonAsync(config,input)).StatusCode);
        var retired=await Read(await owner.PostAsJsonAsync(config,approve with{Version=Version(second),Action="retire"}));
        Assert.Equal(HttpStatusCode.Conflict,(await owner.GetAsync(config+"/export")).StatusCode);
        await Read(await owner.PostAsJsonAsync(path+"/retire",new{version=Version(approved)}));
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync(config,input with{Version=Version(retired)})).StatusCode);
    }
}
