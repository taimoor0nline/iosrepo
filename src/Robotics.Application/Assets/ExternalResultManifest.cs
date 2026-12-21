using System.Text.Json;
using System.Text.Json.Serialization;
using Robotics.Application.Edge;
using Robotics.Application.Identity;

namespace Robotics.Application.Assets;

public sealed record ImportResultManifest(string Base64);
public sealed record ExternalResultManifest(int SchemaVersion,string ResultKind,Guid ProjectId,Guid ProfileRevision,
    string Code,string Name,string ExternalResultId,string Summary,string Outcome,string OccurredAt);
public sealed record ReportedMeasurement(string Name,string Unit,decimal? Observed,decimal? Minimum,decimal? Maximum);
public sealed record BenchHilResultManifest(int SchemaVersion,string ResultKind,Guid ProjectId,Guid ProjectVersion,Guid ProfileRevision,
    Guid TestCaseId,Guid TestCaseVersion,string Code,string Name,string ExternalResultId,string RigReference,string ProcedureReference,
    string CalibrationReference,string RollbackReference,string EvidenceSource,string StartedAt,string OccurredAt,ReportedMeasurement[] Measurements,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Guid? SiteId=null);
public sealed record ImportedCaseBinding(Guid TestCaseId,Guid TestCaseVersion,string RollbackReference);
public sealed record ValidatedResultManifest(CreateEngineeringRecord Record,Guid ProfileRevision,byte[] Bytes,string FileName,
    Guid? ProjectVersion=null,ImportedCaseBinding? CaseBinding=null,Guid? SiteId=null);

public static class ExternalResultRules
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){
        MaxDepth=4, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, PropertyNameCaseInsensitive=false, NumberHandling=JsonNumberHandling.Strict
    };
    public static ValidatedResultManifest Parse(ImportResultManifest request,DateTimeOffset now)
    {
        var bytes=StoredEvidenceRules.Decode(request.Base64,StoredEvidenceRules.ManifestMaxBytes);
        ExternalResultManifest result;
        try
        {
            using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=4});
            if(doc.RootElement.ValueKind!=JsonValueKind.Object||!UniqueProperties(doc.RootElement))
                throw new ArgumentException("Result manifest must be an object with unique properties.");
            if(doc.RootElement.TryGetProperty("resultKind",out var kind)&&kind.ValueKind==JsonValueKind.String&&kind.GetString() is "bench" or "hil" or "site")
            {
                var physical=JsonSerializer.Deserialize<BenchHilResultManifest>(bytes,Json)??throw new ArgumentException("Result manifest required.");
                // System.Decimal can silently round JSON numbers. Require an exact numeric
                // round trip before using any reported value or limit for a comparison.
                if(physical.Measurements is not {Length:>=1 and <=32} ||
                   !JsonElement.DeepEquals(doc.RootElement.GetProperty("measurements"),
                       JsonSerializer.SerializeToElement(physical.Measurements,Json)))
                    throw new ArgumentException("Supply 1–32 measurements with exactly representable decimal values.");
                if(physical.ResultKind=="site"
                    ? physical.SiteId is null || physical.SiteId==Guid.Empty
                    : doc.RootElement.TryGetProperty("siteId",out _))
                    throw new ArgumentException("Only site reports require a site ID.");
                return ParsePhysical(physical,bytes,now);
            }
            result=JsonSerializer.Deserialize<ExternalResultManifest>(bytes,Json)??throw new ArgumentException("Result manifest required.");
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException){throw new ArgumentException("Invalid versioned external result manifest.");}
        if(result.SchemaVersion!=1||result.ResultKind is not ("simulation" or "inspection")||result.ProjectId==Guid.Empty||result.ProfileRevision==Guid.Empty)
            throw new ArgumentException("Unsupported result kind, schema or missing project/revision.");
        if(string.IsNullOrWhiteSpace(result.OccurredAt))throw new ArgumentException("Result date is required.");
        var simulation=result.ResultKind=="simulation";
        var data=new EngineeringInput(result.Code,result.Name,result.ExternalResultId,result.Summary,simulation?"sil":"inspection",null,null,result.Outcome,
            StoredEvidenceRules.Digest(bytes),ObservationTime.Parse(result.OccurredAt),simulation?"external-simulation":"external-perception");
        return new(new(null,result.ProjectId,EngineeringRules.Validate("validation",data,now)),result.ProfileRevision,bytes,simulation?"simulation-result.json":"inspection-result.json");
    }
    private static bool UniqueProperties(JsonElement element)=>element.ValueKind switch
    {
        JsonValueKind.Object=>element.EnumerateObject().GroupBy(p=>p.Name,StringComparer.Ordinal).All(g=>g.Count()==1)
            &&element.EnumerateObject().All(p=>UniqueProperties(p.Value)),
        JsonValueKind.Array=>element.EnumerateArray().All(UniqueProperties),
        _=>true
    };

    // Limits and readings are reported by the operator/provider, not an approved
    // executable safety envelope. Only arithmetic is evaluated by AxonForge.
    private static ValidatedResultManifest ParsePhysical(BenchHilResultManifest result,byte[] bytes,DateTimeOffset now)
    {
        if(result.SchemaVersion!=1||result.EvidenceSource!="measured"||
           new[]{result.ProjectId,result.ProjectVersion,result.ProfileRevision,result.TestCaseId,result.TestCaseVersion}.Any(id=>id==Guid.Empty))
            throw new ArgumentException("Reported measured result and exact revisions required.");
        var start=ObservationTime.Parse(result.StartedAt);var end=ObservationTime.Parse(result.OccurredAt);
        if(start>end||end>now||end-start>TimeSpan.FromDays(7))throw new ArgumentException("Invalid UTC observation interval.");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool passed=true;
        foreach(var m in result.Measurements)
        {
            if(m is null||!names.Add(IdentityRules.Name(m.Name,64)))throw new ArgumentException("Unique measurement names required.");
            IdentityRules.Name(m.Unit,32);
            if(m.Observed is null||m.Minimum is null||m.Maximum is null||m.Minimum>m.Maximum)
                throw new ArgumentException("Observed value and ordered inclusive limits required.");
            if(m.Observed<m.Minimum||m.Observed>m.Maximum)passed=false;
        }
        var rig=IdentityRules.Name(result.RigReference,80);
        var procedure=IdentityRules.Name(result.ProcedureReference,80);
        var calibration=IdentityRules.Name(result.CalibrationReference,80);
        var rollback=IdentityRules.Name(result.RollbackReference,120);
        var detail=$"Reported {result.ResultKind} measurements ({result.Measurements.Length}); rig={rig}; procedure={procedure}; calibration={calibration}. Comparison against reported limits only; independent review required.";
        var data=new EngineeringInput(result.Code,result.Name,result.ExternalResultId,detail,result.ResultKind,null,null,passed?"pass":"fail",
            StoredEvidenceRules.Digest(bytes),end,"measured");
        return new(new(null,result.ProjectId,EngineeringRules.Validate("validation",data,now)),result.ProfileRevision,bytes,
            result.ResultKind+"-result.json",result.ProjectVersion,new(result.TestCaseId,result.TestCaseVersion,rollback), result.SiteId);
    }
}
