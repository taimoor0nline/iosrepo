using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;

public sealed class R08RecordingTests
{
    [Fact]
    public async Task Recording_is_bounded_scoped_ordered_and_keeps_original_provenance()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("REC");
        var asset=await f.Asset(site,"MOTOR");
        var gateway=await f.Gateway(site,"GW");
        var draft=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,gateway.Id)));
        var id=draft.GetProperty("id").GetGuid();
        var approval=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+id+"/approve",
            new {version=draft.GetProperty("version").GetGuid(),approvalReference="RECORD-FIXTURE"}));
        var revision=approval.GetProperty("version").GetGuid();
        var start=DateTimeOffset.UtcNow.AddMinutes(-10);
        object Sample(long seq,int seconds,double value)=>new {channelId=id,approvedRevision=revision,sequence=seq,
            observedAt=start.AddSeconds(seconds),value,quality="good"};
        await Read(await f.Send(HttpMethod.Post,"/api/v1/edge/observations",gateway.Token,
            new {samples=new[]{Sample(2,10,15.5),Sample(1,5,10.25),Sample(3,20,99)}}));
        string Query(Guid channel,DateTimeOffset from,DateTimeOffset to)=>
            "/api/v1/observations/recording?channelId="+channel+"&observedFrom="+Uri.EscapeDataString(from.ToString("O"))+
            "&observedToExclusive="+Uri.EscapeDataString(to.ToString("O"));
        var path=Query(id,start,start.AddSeconds(20));
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.GetAsync(Query(id,start,start.AddDays(2)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.GetAsync("/api/v1/observations/recording")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.GetAsync(Query(Guid.NewGuid(),start,start.AddSeconds(20)))).StatusCode);
        var recording=await Read(await f.H.Client.GetAsync(path));
        Assert.Equal(1,recording.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("recorded-telemetry",recording.GetProperty("recordingKind").GetString());
        var entries=recording.GetProperty("entries");
        Assert.Equal(2,entries.GetArrayLength());
        Assert.Equal(0,entries[0].GetProperty("offsetMilliseconds").GetInt64());
        Assert.Equal(5000,entries[1].GetProperty("offsetMilliseconds").GetInt64());
        Assert.Equal(10.25,entries[0].GetProperty("observation").GetProperty("value").GetDouble());
        Assert.Equal(15.5,entries[1].GetProperty("observation").GetProperty("value").GetDouble());
        Assert.Equal("fixture",entries[0].GetProperty("observation").GetProperty("sourceKind").GetString());
        Assert.Equal("Cel",entries[0].GetProperty("observation").GetProperty("unit").GetString());
        Assert.Equal(revision,entries[0].GetProperty("observation").GetProperty("approvedRevision").GetGuid());
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await f.H.Client.PostAsJsonAsync(path,new {})).StatusCode);
        var outside=new Robotics.Domain.Records.RecordScope(f.H.Scope.OrganizationId,Guid.NewGuid());
        await new Robotics.Infrastructure.Identity.PostgresLocalIdentity(f.H.Source,TimeProvider.System)
            .ProvisionAsync(outside,"Organization","Outside workspace","outside-recording-admin","Outside admin",IdentityHarness.AdminPassword);
        using var other=new HttpClient {BaseAddress=f.H.Client.BaseAddress};
        var session=await Read(await f.H.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new {username="outside-recording-admin",password=IdentityHarness.AdminPassword}));
        other.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",session.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(path)).StatusCode);
        // Populate a large historical fixture directly to exercise the export bound rather than
        // changing ingestion limits or bypassing the authenticated production API.
        await using var seed=f.H.Source.CreateCommand("""
            INSERT INTO observations(id,organization_id,workspace_id,channel_id,approved_revision,generation,sequence,observed_at,received_at,value,quality)
            SELECT gen_random_uuid(),@org,@work,@channel,@revision,1,n+100,@base+(n*interval '5 seconds'),now(),n,'good'
            FROM generate_series(1,1001) AS n
            """);
        seed.Parameters.AddWithValue("org",f.H.Scope.OrganizationId);
        seed.Parameters.AddWithValue("work",f.H.Scope.WorkspaceId);
        seed.Parameters.AddWithValue("channel",id);
        seed.Parameters.AddWithValue("revision",revision);
        seed.Parameters.AddWithValue("base",start.AddHours(-2));
        await seed.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.BadRequest,(await f.H.Client.GetAsync(Query(id,start.AddHours(-2),start))).StatusCode);
    }
}
