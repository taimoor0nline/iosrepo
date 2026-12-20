using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class R08ObservationTests
{
    const string Ingest="/api/v1/edge/observations";
    const string History="/api/v1/observations";

    [Fact]
    public async Task Approved_measurements_are_durable_idempotent_rate_bounded_and_gateway_scoped()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("S");
        var a=await f.Asset(site,"A");
        var g=await f.Gateway(site,"G");
        var other=await f.Gateway(site,"G2");
        var draft=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(a,g.Id)));
        var id=draft.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",
            new {version=draft.GetProperty("version").GetGuid(),approvalReference="FIXTURE-1"}));
        var rev=approved.GetProperty("version").GetGuid();
        var now=DateTimeOffset.UtcNow.AddMinutes(-3);
        object Sample(long seq,double value=22,string quality="good",DateTimeOffset? time=null,Guid? channel=null,Guid? revision=null)=>
            new {channelId=channel??id,approvedRevision=revision??rev,sequence=seq,value,quality,observedAt=time??now.AddSeconds(seq*5)};
        Task<HttpResponseMessage> Send(string token,params object[] values)=>f.Send(HttpMethod.Post,Ingest,token,new {samples=values});
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Client.PostAsJsonAsync(Ingest,new {samples=new[]{Sample(1)}})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Send(other.Token,Sample(1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Send(g.Token,Sample(1,quality:"unknown"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Send(g.Token,Sample(1,revision:Guid.NewGuid()))).StatusCode);
        var first=await Read(await Send(g.Token,Sample(2),Sample(1)));
        Assert.Equal(2,first.GetProperty("accepted").GetInt32());
        var repeat=await Read(await Send(g.Token,Sample(1)));
        Assert.Equal(1,repeat.GetProperty("duplicates").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,(await Send(g.Token,Sample(1,23))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Send(g.Token,Sample(3,time:now.AddSeconds(7)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Send(g.Token,Sample(3,time:now.AddDays(-8)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Send(g.Token,Sample(3),Sample(4,channel:Guid.NewGuid()))).StatusCode);
        var result=await Read(await f.H.Client.GetAsync(History+"?channelId="+id+"&pageSize=10"));
        Assert.Equal(2,result.GetProperty("totalCount").GetInt32());
        var row=result.GetProperty("items")[0];
        Assert.Equal(id,row.GetProperty("channelId").GetGuid());
        Assert.Equal(a,row.GetProperty("assetId").GetGuid());
        Assert.Equal("fixture",row.GetProperty("sourceKind").GetString());
        Assert.Equal("Cel",row.GetProperty("unit").GetString());
        Assert.Equal(rev,row.GetProperty("approvedRevision").GetGuid());
        Assert.Equal(2,row.GetProperty("sequence").GetInt64());
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(History)).StatusCode);
        var start=Uri.EscapeDataString(now.AddSeconds(10).ToString("O"));
        var end=Uri.EscapeDataString(now.AddSeconds(15).ToString("O"));
        Assert.Equal(1,(await Read(await f.H.Client.GetAsync(History+"?observedFrom="+start+"&observedToExclusive="+end))).GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.GetAsync(History+"?observedFrom="+end+"&observedToExclusive="+start)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.GetAsync(History+"?sortBy=unknown")).StatusCode);
        var provision=new Robotics.Infrastructure.Identity.PostgresLocalIdentity(f.H.Source,TimeProvider.System);
        var outside=new Robotics.Domain.Records.RecordScope(f.H.Scope.OrganizationId,Guid.NewGuid());
        await provision.ProvisionAsync(outside,"Organization","Other workspace","outside-admin","Outside administrator",IdentityHarness.AdminPassword);
        using var otherClient=new HttpClient { BaseAddress=f.H.Client.BaseAddress };
        var session=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new {username="outside-admin",password=IdentityHarness.AdminPassword}));
        otherClient.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",session.GetProperty("token").GetString());
        Assert.Equal(0,(await Read(await otherClient.GetAsync(History+"?channelId="+id))).GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.GetAsync(Channels+"/"+id)).StatusCode);
        Assert.Equal(0,(await Read(await otherClient.GetAsync(Channels))).GetProperty("unfilteredCount").GetInt32());
        await using(var audit=f.H.Source.CreateCommand("SELECT count(*) FROM identity_events WHERE target_id=@id AND action IN ('channel.created','channel.approved')"))
        {
            audit.Parameters.AddWithValue("id",id);
            Assert.Equal(2L,(long)(await audit.ExecuteScalarAsync())!);
        }
        var concurrent=await Task.WhenAll(Send(g.Token,Sample(3)),Send(g.Token,Sample(3)));
        var receipts=await Task.WhenAll(concurrent.Select(Read));
        Assert.Equal(1,receipts.Sum(x=>x.GetProperty("accepted").GetInt32()));
        Assert.Equal(1,receipts.Sum(x=>x.GetProperty("duplicates").GetInt32()));
        await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/retire",new {version=rev}));
        Assert.Equal(HttpStatusCode.NotFound,(await Send(g.Token,Sample(3))).StatusCode);
        await Read(await f.H.Client.PostAsJsonAsync("/api/v1/edge-management/"+g.Id+"/revoke",new {version=g.Version}));
        Assert.Equal(HttpStatusCode.Unauthorized,(await Send(g.Token,Sample(4))).StatusCode);
        Assert.Equal(3,(await Read(await f.H.Client.GetAsync(History))).GetProperty("totalCount").GetInt32());
    }
}
