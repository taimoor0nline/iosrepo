using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Robotics.Application.Identity;
using Robotics.Infrastructure.Identity;
using Robotics.Domain.Records;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class R08CapacityTests
{
    [Fact]
    public async Task Capacity_reports_scoped_provenance_retention_budget_and_bounded_concurrent_receipts()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("CAPACITY");var asset=await f.Asset(site,"A");var gateway=await f.Gateway(site,"G");
        async Task<(Guid Id,Guid Revision)> Channel(string code,string kind,int interval)
        {
            var draft=await Read(await f.H.Client.PostAsJsonAsync(Channels,new {assetId=asset,gatewayId=gateway.Id,
                code,name=code,protocol="mqtt",sourceRef="capacity."+code,unit="Cel",sourceKind=kind,minIntervalSeconds=interval}));
            var id=draft.GetProperty("id").GetGuid();
            var approved=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",new {version=draft.GetProperty("version").GetGuid(),approvalReference="CAPACITY-FIXTURE"}));
            return (id,approved.GetProperty("version").GetGuid());
        }
        var fixture=await Channel("FIXTURE","fixture",5);
        var measured=await Channel("MEASURED","measured",1);
        var p=await Read(await f.H.Client.PostAsJsonAsync("/api/v1/telemetry-retention",new {channelId=measured.Id,retentionDays=30,enabled=true}));
        var policy=p.GetProperty("id").GetGuid();
        var version=p.GetProperty("version").GetGuid();
        var schedule=await Read(await f.H.Client.PutAsJsonAsync("/api/v1/telemetry-retention/"+policy+"/schedule",
            new {version,scheduleEnabled=true,evidenceHold=false,confirmation="SCHEDULE"}));
        var now=DateTimeOffset.UtcNow.AddMinutes(-15);
        object Sample((Guid Id,Guid Revision) channel,int i,int spacing)=>new {channelId=channel.Id,approvedRevision=channel.Revision,
            sequence=i+1,value=(double)i,quality="good",observedAt=now.AddSeconds(spacing*i)};
        Task<HttpResponseMessage> Send(object[] samples)=>f.Send(HttpMethod.Post,"/api/v1/edge/observations",gateway.Token,new{samples});
        var batches=Enumerable.Range(0,10).Select(n=>Enumerable.Range(n*10,10).Select(i=>Sample(fixture,i,5)).ToArray()).ToArray();
        var receipts=await Task.WhenAll(batches.Select(async batch=>await Read(await Send(batch))));
        Assert.Equal(100,receipts.Sum(x=>x.GetProperty("accepted").GetInt32()));
        var retries=await Task.WhenAll(batches.Select(async batch=>await Read(await Send(batch))));
        Assert.Equal(100,retries.Sum(x=>x.GetProperty("duplicates").GetInt32()));
        // A synthetic test exercises the measured-source classification, not physical evidence.
        await Read(await Send(new[]{Sample(measured,0,1)}));
        const string path="/api/v1/telemetry-retention/capacity";
        var result=await Read(await f.H.Client.GetAsync(path));
        Assert.Equal(2,result.GetProperty("approvedChannels").GetInt64());
        Assert.Equal(103680,result.GetProperty("configuredDailySamples").GetInt64());
        Assert.Equal(1,result.GetProperty("scheduledAboveDailyPurgeLimit").GetInt64());
        Assert.Equal(1,result.GetProperty("channelsWithoutScheduledRetention").GetInt64());
        Assert.Equal(100,result.GetProperty("fixtureReceived").GetInt32());
        Assert.Equal(1,result.GetProperty("measuredReceived").GetInt32());
        Assert.False(result.GetProperty("scheduledWorkerEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(path)).StatusCode);
        await Read(await f.H.Client.PutAsJsonAsync("/api/v1/telemetry-retention/"+policy+"/schedule",
            new {version=schedule.GetProperty("version").GetGuid(),scheduleEnabled=true,evidenceHold=true,confirmation="SCHEDULE"}));
        result=await Read(await f.H.Client.GetAsync(path));
        Assert.Equal(1,result.GetProperty("evidenceHeldChannels").GetInt64());
        Assert.Equal(0,result.GetProperty("scheduledChannels").GetInt64());
        Assert.Equal(0,result.GetProperty("scheduledAboveDailyPurgeLimit").GetInt64());
        var provision=new PostgresLocalIdentity(f.H.Source,TimeProvider.System);
        var scope=new RecordScope(f.H.Scope.OrganizationId,Guid.NewGuid());
        await provision.ProvisionAsync(scope,"Organization","Other workspace","outside-capacity","Admin",IdentityHarness.AdminPassword);
        var login=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new{username="outside-capacity",password=IdentityHarness.AdminPassword}));
        using var other=new HttpClient{BaseAddress=f.H.Client.BaseAddress};
        other.DefaultRequestHeaders.Authorization=new("Bearer",login.GetProperty("token").GetString());
        result=await Read(await other.GetAsync(path));
        Assert.Equal(0,result.GetProperty("approvedChannels").GetInt64());
        Assert.Equal(0,result.GetProperty("fixtureReceived").GetInt32());
        Assert.Equal(0,result.GetProperty("measuredReceived").GetInt32());
    }
}
