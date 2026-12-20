using System.Net;
using System.Net.Http.Json;
using Robotics.Infrastructure.Edge;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R08ScheduledRetentionTests
{
    [Fact]
    public async Task Explicit_schedule_respects_hold_and_scope_and_archives_sequence_keys()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("SHOP");var asset=await f.Asset(site,"A");var edge=await f.Gateway(site,"G");
        var draft=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,edge.Id)));
        var channel=draft.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+channel+"/approve",
            new {version=draft.GetProperty("version").GetGuid(),approvalReference="FIXTURE"}));
        var rev=approved.GetProperty("version").GetGuid();
        var now=DateTimeOffset.UtcNow.AddMinutes(-2);
        await Read(await f.Send(HttpMethod.Post,"/api/v1/edge/observations",edge.Token,new {samples=new[]{
            new {channelId=channel,approvedRevision=rev,sequence=1L,value=20.0,quality="good",observedAt=now},
            new {channelId=channel,approvedRevision=rev,sequence=2L,value=21.0,quality="good",observedAt=now.AddSeconds(5)}
        }}));
        await using(var age=f.H.Source.CreateCommand("UPDATE observations SET observed_at=now()-interval '30 days',received_at=now()-interval '30 days' WHERE channel_id=@channel AND sequence=1"))
        {age.Parameters.AddWithValue("channel",channel);await age.ExecuteNonQueryAsync();}
        const string root="/api/v1/telemetry-retention";
        var policy=await Read(await f.H.Client.PostAsJsonAsync(root,new {channelId=channel,retentionDays=8,enabled=true}));
        var id=policy.GetProperty("id").GetGuid();var version=policy.GetProperty("version").GetGuid();
        var route=root+"/"+id+"/schedule";
        var worker=new ScheduledRetentionRunner(f.H.Source,TimeProvider.System);
        Assert.False(await worker.RunOneAsync(default));
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.PutAsJsonAsync(route,new {version,scheduleEnabled=true,evidenceHold=false})).StatusCode);
        var held=await Read(await f.H.Client.PutAsJsonAsync(route,new {version,scheduleEnabled=true,evidenceHold=true,confirmation="SCHEDULE"}));
        async Task ForceDue()
        {
            await using var due=f.H.Source.CreateCommand("UPDATE telemetry_retention SET next_scheduled_at=now()-interval '1 minute' WHERE id=@id");
            due.Parameters.AddWithValue("id",id);await due.ExecuteNonQueryAsync();
        }
        await ForceDue();
        Assert.False(await worker.RunOneAsync(default));
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.GetAsync(root+"/"+id+"/preview")).StatusCode);
        await Read(await f.H.Client.PutAsJsonAsync(route,new {version=held.GetProperty("version").GetGuid(),scheduleEnabled=true,evidenceHold=false,confirmation="SCHEDULE"}));
        Assert.False(await worker.RunOneAsync(default));
        await ForceDue();
        var claims=await Task.WhenAll(worker.RunOneAsync(default),worker.RunOneAsync(default));
        Assert.Single(claims,x=>x);
        Assert.False(await worker.RunOneAsync(default));
        await using var count=f.H.Source.CreateCommand("SELECT count(*) FROM purged_observation_keys WHERE channel_id=@channel AND sequence=1");
        count.Parameters.AddWithValue("channel",channel);
        Assert.Equal(1L,(long)(await count.ExecuteScalarAsync())!);
        var rows=await Read(await f.H.Client.GetAsync("/api/v1/observations?channelId="+channel));
        Assert.Equal(1,rows.GetProperty("totalCount").GetInt32());
        var policies=await Read(await f.H.Client.GetAsync(root));
        Assert.True(policies.GetProperty("items")[0].GetProperty("scheduleEnabled").GetBoolean());
        Assert.Equal(1,policies.GetProperty("items")[0].GetProperty("totalPurged").GetInt32());
    }
}
