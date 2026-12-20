using System.Net;
using System.Net.Http.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;
namespace Robotics.Tests;
public sealed class R23ChannelTemplateTests
{
    [Fact]
    public async Task Approved_mapping_reuse_requires_compatible_profiles_and_creates_unapproved_draft()
    {
        await using var f=await Fixture.CreateAsync();
        var s1=await f.Site("SOURCE");var s2=await f.Site("TARGET");
        var a1=await f.Asset(s1,"A1");var a2=await f.Asset(s2,"A2");var wrong=await f.Asset(s2,"WRONG");
        var g1=await f.Gateway(s1,"G1");var g2=await f.Gateway(s2,"G2");
        async Task<(Guid Id,Guid Version)> Profile(Guid id,string model)
        {
            var p=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles",new {assetId=id,revision=1,name="Profile",manufacturer="Maker",model,documentReference="DOC"}));
            var pid=p.GetProperty("id").GetGuid();
            var approved=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+pid+"/approve",new {version=p.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
            return(pid,approved.GetProperty("version").GetGuid());
        }
        var p1=await Profile(a1,"M");var p2=await Profile(a2,"M");var pw=await Profile(wrong,"Different");
        var original=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(a1,g1.Id)));
        var id=original.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",new {version=original.GetProperty("version").GetGuid(),approvalReference="REVIEW"}));
        var version=approved.GetProperty("version").GetGuid();
        string route=Channels+"/"+id+"/reuse";
        object Request(Guid target,Guid gateway,Guid v,string code="NEW")=>new {version=v,sourceProfileId=p1.Id,targetProfileId=target,gatewayId=gateway,code,name="Copied channel",sourceRef="target.sensor",compatibilityReference="COMPAT-1"};
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(route,Request(pw.Id,g2.Id,version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(route,Request(p2.Id,g1.Id,version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PostAsJsonAsync(route,Request(p2.Id,g2.Id,Guid.NewGuid()))).StatusCode);
        var copy=await Read(await f.H.Client.PostAsJsonAsync(route,Request(p2.Id,g2.Id,version)));
        var copyId=copy.GetProperty("id").GetGuid();
        var detail=await Read(await f.H.Client.GetAsync(Channels+"/"+copyId));
        Assert.Equal("draft",detail.GetProperty("lifecycle").GetString());
        Assert.Equal(id,detail.GetProperty("templateChannelId").GetGuid());
        Assert.Equal(version,detail.GetProperty("templateChannelRevision").GetGuid());
        Assert.Equal(p2.Id,detail.GetProperty("templateTargetProfileId").GetGuid());
        Assert.Equal(a2,detail.GetProperty("assetId").GetGuid());
        Assert.Equal("target.sensor",detail.GetProperty("sourceRef").GetString());
        Assert.Equal("fixture",detail.GetProperty("sourceKind").GetString());
        Assert.Empty((await Read(await f.Send(HttpMethod.Get,DeviceChannels,g2.Token))).EnumerateArray());
        await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+copyId+"/approve",new {version=copy.GetProperty("version").GetGuid(),approvalReference="TARGET-REVIEW"}));
        Assert.Single((await Read(await f.Send(HttpMethod.Get,DeviceChannels,g2.Token))).EnumerateArray());
        var second=await Read(await f.H.Client.PostAsJsonAsync(route,Request(p2.Id,g2.Id,version,"NEW2")));
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/equipment-profiles/"+p2.Id+"/retire",new {version=p2.Version}));
        Assert.Equal(HttpStatusCode.Conflict,(await f.H.Client.PostAsJsonAsync(Channels+"/"+second.GetProperty("id").GetGuid()+"/approve",new {version=second.GetProperty("version").GetGuid(),approvalReference="NO"})).StatusCode);
    }
}
