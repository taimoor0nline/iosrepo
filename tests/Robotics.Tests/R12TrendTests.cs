using System.Net;
using System.Net.Http.Json;
using Robotics.Application.Edge;
using Xunit;
using static Robotics.Tests.R07ChannelTests;

namespace Robotics.Tests;
public sealed class R12TrendTests
{
    [Fact]
    public void Stats_are_separated_by_provenance_revision_unit_and_generation_and_exclude_bad_samples()
    {
        var from=DateTimeOffset.UtcNow;var channel=Guid.NewGuid();var rev=Guid.NewGuid();
        ObservationEntry Sample(double value,string quality,string source="measured",int generation=1,string unit="Cel",Guid? revision=null,int seconds=1)
            =>new(Guid.NewGuid(),channel,revision??rev,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"CH","mqtt",source,unit,generation,1,from.AddSeconds(seconds),from.AddSeconds(seconds),value,quality);
        var samples=new[]{Sample(10,"good"),Sample(20,"good"),Sample(100,"bad"),Sample(50,"uncertain"),
            Sample(200,"good","fixture"),Sample(200,"good",generation:2),Sample(200,"good",unit:"K"),
            Sample(200,"good",revision:Guid.NewGuid()),Sample(1,"bad",seconds:310)};
        var trend=TelemetryTrends.Create(new(1,"recorded-telemetry-export",channel,from,from.AddHours(1),from,samples.Select(x=>new RecordedObservation(0,x)).ToArray()),5);
        Assert.Equal(5,trend.Series.Length);
        Assert.Equal(samples.Length,trend.SampleCount);
        var series=Assert.Single(trend.Series,x=>x.SourceKind=="measured"&&x.Unit=="Cel"&&x.Generation==1&&x.ApprovedRevision==rev);
        Assert.Equal(2,series.Buckets.Length);
        var b=series.Buckets[0];
        Assert.Equal(10,b.Minimum);Assert.Equal(15,b.Mean);Assert.Equal(20,b.Maximum);
        Assert.Equal(2,b.Good);Assert.Equal(1,b.Bad);Assert.Equal(1,b.Uncertain);
        Assert.Null(series.Buckets[1].Mean);
        Assert.Throws<ArgumentException>(()=>TelemetryTrends.ValidateBucket(1));
    }

    [Fact]
    public async Task Scoped_trend_endpoint_reports_actual_recorded_fixture_observations()
    {
        await using var f=await Fixture.CreateAsync();
        var site=await f.Site("S");var asset=await f.Asset(site,"A");var edge=await f.Gateway(site,"G");
        var draft=await Read(await f.H.Client.PostAsJsonAsync(Channels,Mapping(asset,edge.Id)));
        var channel=draft.GetProperty("id").GetGuid();
        var approved=await Read(await f.H.Client.PostAsJsonAsync(Channels+"/"+channel+"/approve",new {version=draft.GetProperty("version").GetGuid(),approvalReference="FIXTURE"}));
        var rev=approved.GetProperty("version").GetGuid();var now=DateTimeOffset.UtcNow.AddMinutes(-2);
        await Read(await f.Send(HttpMethod.Post,"/api/v1/edge/observations",edge.Token,new {samples=new[]{
            new {channelId=channel,approvedRevision=rev,sequence=1L,value=10.0,quality="good",observedAt=now},
            new {channelId=channel,approvedRevision=rev,sequence=2L,value=20.0,quality="good",observedAt=now.AddSeconds(5)}
        }}));
        string q="/api/v1/observations/trend?channelId="+channel+"&observedFrom="+Uri.EscapeDataString(now.AddMinutes(-1).ToString("O"))+
            "&observedToExclusive="+Uri.EscapeDataString(now.AddMinutes(1).ToString("O"))+"&bucketMinutes=5";
        Assert.Equal(HttpStatusCode.Unauthorized,(await f.H.Anonymous.GetAsync(q)).StatusCode);
        var report=await Read(await f.H.Client.GetAsync(q));
        Assert.Equal(2,report.GetProperty("sampleCount").GetInt32());
        var series=report.GetProperty("series")[0];
        Assert.Equal("fixture",series.GetProperty("sourceKind").GetString());
        Assert.Equal(15,series.GetProperty("buckets")[0].GetProperty("mean").GetDouble());
        Assert.Equal(HttpStatusCode.NotFound,(await f.H.Client.GetAsync(q.Replace(channel.ToString(),Guid.NewGuid().ToString()))).StatusCode);
    }
}
