using System.Text.Json;
using System.Text.Json.Serialization;
using Robotics.Application.Edge;
using Robotics.Application.Identity;

namespace Robotics.Application.Assets;

public sealed record ImportResultManifest(string Base64);
public sealed record ExternalResultManifest(int SchemaVersion,string ResultKind,Guid ProjectId,Guid ProfileRevision,
    string Code,string Name,string ExternalResultId,string Summary,string Outcome,string OccurredAt);
public sealed record ValidatedResultManifest(CreateEngineeringRecord Record,Guid ProfileRevision,byte[] Bytes,string FileName);

public static class ExternalResultRules
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){
        MaxDepth=4, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, PropertyNameCaseInsensitive=false
    };
    public static ValidatedResultManifest Parse(ImportResultManifest request,DateTimeOffset now)
    {
        var bytes=StoredEvidenceRules.Decode(request.Base64,StoredEvidenceRules.ManifestMaxBytes);
        ExternalResultManifest result;
        try
        {
            using var doc=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=4});
            if(doc.RootElement.ValueKind!=JsonValueKind.Object||
                doc.RootElement.EnumerateObject().GroupBy(p=>p.Name,StringComparer.Ordinal).Any(g=>g.Count()!=1))
                throw new ArgumentException("Result manifest must be an object with unique properties.");
            result=JsonSerializer.Deserialize<ExternalResultManifest>(bytes,Json)??throw new ArgumentException("Result manifest required.");
        }
        catch(JsonException){throw new ArgumentException("Invalid versioned external result manifest.");}
        if(result.SchemaVersion!=1||result.ResultKind is not ("simulation" or "inspection")||result.ProjectId==Guid.Empty||result.ProfileRevision==Guid.Empty)
            throw new ArgumentException("Unsupported result kind, schema or missing project/revision.");
        if(string.IsNullOrWhiteSpace(result.OccurredAt))throw new ArgumentException("Result date is required.");
        var simulation=result.ResultKind=="simulation";
        var data=new EngineeringInput(result.Code,result.Name,result.ExternalResultId,result.Summary,simulation?"sil":"inspection",null,null,result.Outcome,
            StoredEvidenceRules.Digest(bytes),ObservationTime.Parse(result.OccurredAt),simulation?"external-simulation":"external-perception");
        return new(new(null,result.ProjectId,EngineeringRules.Validate("validation",data,now)),result.ProfileRevision,bytes,simulation?"simulation-result.json":"inspection-result.json");
    }
}
