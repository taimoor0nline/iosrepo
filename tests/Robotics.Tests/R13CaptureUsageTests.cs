using System.Net;
using System.Net.Http.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R13CaptureUsageTests
{
    [Fact]
    public async Task Only_generated_capture_requests_are_metered_with_distinct_provenance()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("USAGE");var asset=await f.Asset(site,"ASSET");var gateway=await f.Gateway(site,"GW");
        var channel=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,gateway.Id)));
        var id=channel.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",new{version=channel.GetProperty("version").GetGuid(),approvalReference="FIXTURE"}));
        var now=DateTimeOffset.UtcNow;
        var sample=now.AddMinutes(-5);
        await Read(await f.Send(HttpMethod.Post,"/api/v1/edge/observations",gateway.Token,new{samples=new[]{new{channelId=id,approvedRevision=approved.GetProperty("version").GetGuid(),sequence=1,observedAt=sample.ToString("O"),value=7.0,quality="good"}}}));
        string Query(DateTimeOffset from,DateTimeOffset to,string prefix="observed")=>"?"+prefix+"From="+Uri.EscapeDataString(from.ToString("O"))+"&"+prefix+"ToExclusive="+Uri.EscapeDataString(to.ToString("O"));
        var report="/api/v1/workspace/capture-usage?from="+Uri.EscapeDataString(now.AddHours(-1).ToString("O"))+"&toExclusive="+Uri.EscapeDataString(now.AddHours(1).ToString("O"));
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(report)).StatusCode);
        Assert.Equal(0,(await Read(await f.H.Client.GetAsync(report))).GetProperty("fixtureCaptures").GetInt64());
        var capture="/api/v1/integrations/handoff/assets/"+asset+"/capture"+Query(sample.AddMinutes(-1),sample.AddMinutes(1))+"&channelId="+id;
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(capture)).StatusCode);
        await Read(await f.H.Client.GetAsync(capture));
        await Read(await f.H.Client.GetAsync(capture));
        var usage=await Read(await f.H.Client.GetAsync(report));
        Assert.Equal(2,usage.GetProperty("fixtureCaptures").GetInt64());
        Assert.Equal(2,usage.GetProperty("fixtureSamples").GetInt64());
        Assert.Equal(0,usage.GetProperty("measuredCaptures").GetInt64());
        Assert.Equal("server-generated-captures-not-billing",usage.GetProperty("meaning").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.GetAsync("/api/v1/workspace/capture-usage")).StatusCode);
    }
}
