using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class INT18ChannelBindingTests
{
    private static Guid Id(JsonElement value) => value.GetProperty("id").GetGuid();
    private static Guid Version(JsonElement value) => value.GetProperty("version").GetGuid();

    [Fact]
    public async Task Concurrent_approvals_cannot_make_one_gateway_signal_ambiguous()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("S");
        var asset=await f.Asset(site,"PUMP");
        var gateway=await f.Gateway(site,"A");
        var other=await f.Gateway(site,"B");
        var client=f.H.Client;
        async Task<JsonElement> Draft(string code,Guid device) =>
            await Read(await client.PostAsJsonAsync(Channels,Mapping(asset,device,"modbus-rtu",code:code)));
        Task<HttpResponseMessage> Approve(JsonElement draft) =>
            client.PostAsJsonAsync($"{Channels}/{Id(draft)}/approve",new {version=Version(draft),approvalReference="REF"});
        var first=await Draft("R1",gateway.Id);
        var second=await Draft("R2",gateway.Id);
        var results=await Task.WhenAll(Approve(first),Approve(second));
        Assert.Single(results,r=>r.StatusCode==HttpStatusCode.Conflict);
        var winner=await Read(Assert.Single(results,r=>r.IsSuccessStatusCode));
        Assert.Single((await Read(await f.Send(HttpMethod.Get,DeviceChannels,gateway.Token))).EnumerateArray());
        await Read(await Approve(await Draft("R3",other.Id)));
        await Read(await client.PostAsJsonAsync($"{Channels}/{Id(winner)}/retire",new {version=Version(winner)}));
        await Read(await Approve(Id(first)==Id(winner)?second:first));
    }

    [Fact]
    public async Task Reused_signal_requires_the_original_target_revision_and_stops_when_it_is_retired()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("S");
        var source=await f.Asset(site,"SOURCE");
        var target=await f.Asset(site,"TARGET");
        var third=await f.Asset(site,"THIRD");
        var gateway=await f.Gateway(site,"G");
        var client=f.H.Client;
        const string profiles="/api/v1/equipment-profiles";
        async Task<JsonElement> Profile(Guid assetId,int revision,string model)
        {
            var draft=await Read(await client.PostAsJsonAsync(profiles,new {assetId,revision,name="P",manufacturer="Maker",model,documentReference="REF"}));
            return await Read(await client.PostAsJsonAsync($"{profiles}/{Id(draft)}/approve",new {version=Version(draft),approvalReference="REF"}));
        }
        Task<HttpResponseMessage> Copy(JsonElement channel,JsonElement from,JsonElement to,string code)=>
            client.PostAsJsonAsync($"{Channels}/{Id(channel)}/reuse",new {version=Version(channel),sourceProfileId=Id(from),
                targetProfileId=Id(to), gatewayId=gateway.Id, code, name=code, sourceRef="mapping."+code, compatibilityReference="MANUAL"});
        Task<HttpResponseMessage> Approve(JsonElement draft) =>
            client.PostAsJsonAsync($"{Channels}/{Id(draft)}/approve",new {version=Version(draft),approvalReference="REF"});
        var p1=await Profile(source,1,"M");
        var p2=await Profile(target,1,"M");
        var p3=await Profile(third,1,"M");
        var original=await Read(await Approve(await Read(await client.PostAsJsonAsync(Channels,Mapping(source,gateway.Id,"modbus-tcp")))));
        var copy=await Read(await Approve(await Read(await Copy(original,p1,p2,"COPY"))));
        var alternate=await Profile(target,2,"OTHER");
        var unrelated=await Profile(third,2,"OTHER");
        Assert.Equal(HttpStatusCode.BadRequest,(await Copy(copy,alternate,unrelated,"WRONG")).StatusCode);
        var pending=await Read(await Copy(copy,p2,p3,"PENDING"));
        var fromOriginal=await Read(await Copy(original,p1,p3,"DIRECT"));
        var now=DateTimeOffset.UtcNow.AddMinutes(-1);
        Task<HttpResponseMessage> Send(long sequence) => f.Send(HttpMethod.Post,"/api/v1/edge/observations",gateway.Token,
            new {samples=new[]{new {channelId=Id(copy),approvedRevision=Version(copy),sequence,value=42,
                quality="uncertain",observedAt=now.AddSeconds(sequence*5)}}});
        await Read(await Send(1));
        await Read(await client.PostAsJsonAsync($"{profiles}/{Id(p2)}/retire",new {version=Version(p2)}));
        Assert.Equal(HttpStatusCode.Conflict,(await Approve(pending)).StatusCode);
        Assert.Equal(Id(original),Id(Assert.Single((await Read(await f.Send(HttpMethod.Get,DeviceChannels,gateway.Token))).EnumerateArray())));
        Assert.Equal(HttpStatusCode.NotFound,(await Send(2)).StatusCode);
        var history=await Read(await client.GetAsync($"/api/v1/observations?channelId={Id(copy)}"));
        Assert.Equal(1,history.GetProperty("totalCount").GetInt32());
        await Read(await client.PostAsJsonAsync($"{Channels}/{Id(original)}/retire",new {version=Version(original)}));
        Assert.Equal(HttpStatusCode.Conflict,(await Approve(fromOriginal)).StatusCode);
    }
}
