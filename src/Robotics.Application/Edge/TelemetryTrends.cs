namespace Robotics.Application.Edge;

public sealed record TrendBucket(DateTimeOffset From,DateTimeOffset ToExclusive,int Good,int Uncertain,int Bad,double? Minimum,double? Mean,double? Maximum);
public sealed record TrendSeries(Guid ApprovedRevision,string SourceKind,string Unit,int Generation,TrendBucket[] Buckets);
public sealed record TrendReport(int SchemaVersion,Guid ChannelId,DateTimeOffset ObservedFrom,DateTimeOffset ObservedToExclusive,
    DateTimeOffset CapturedAt,int BucketMinutes,int SampleCount,TrendSeries[] Series);

public static class TelemetryTrends
{
    public static void ValidateBucket(int minutes)
    {
        if(minutes is not (5 or 15 or 60))throw new ArgumentException("Choose 5, 15 or 60 minute buckets.");
    }
    public static TrendReport Create(ObservationRecording recording,int minutes)
    {
        ValidateBucket(minutes);
        var from=recording.ObservedFrom;var to=recording.ObservedToExclusive;
        var width=TimeSpan.FromMinutes(minutes).Ticks;
        // Preserve approved revision, provenance, unit and device generation as independent series.
        var series=recording.Entries.Select(x=>x.Observation).GroupBy(x=>new{x.ApprovedRevision,x.SourceKind,x.Unit,x.Generation})
            .OrderBy(x=>x.Key.SourceKind,StringComparer.Ordinal).ThenBy(x=>x.Key.ApprovedRevision).ThenBy(x=>x.Key.Unit,StringComparer.Ordinal).ThenBy(x=>x.Key.Generation)
            .Select(g=>new TrendSeries(g.Key.ApprovedRevision,g.Key.SourceKind,g.Key.Unit,g.Key.Generation,
                g.GroupBy(x=>(x.ObservedAt-from).Ticks/width).OrderBy(x=>x.Key).Select(bucket=>{
                    var start=from.AddTicks(bucket.Key*width);
                    var end=start.AddTicks(width);if(end>to)end=to;
                    var values=bucket.Where(x=>x.Quality=="good").Select(x=>x.Value).ToArray();
                    if(values.Length==0)return new TrendBucket(start,end,0,bucket.Count(x=>x.Quality=="uncertain"),bucket.Count(x=>x.Quality=="bad"),null,null,null);
                    // Normalize before summation so even finite extreme magnitudes cannot overflow the mean.
                    var scale=values.Max(Math.Abs);
                    var mean=scale==0?0:scale*values.Average(x=>x/scale);
                    return new TrendBucket(start,end,values.Length,bucket.Count(x=>x.Quality=="uncertain"),bucket.Count(x=>x.Quality=="bad"),values.Min(),mean,values.Max());
                }).ToArray())).ToArray();
        return new(1,recording.ChannelId,from,to,recording.CapturedAt,minutes,recording.Entries.Length,series);
    }
}
