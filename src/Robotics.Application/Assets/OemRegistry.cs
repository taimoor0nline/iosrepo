using System.Text.Json;
using System.Text.Json.Serialization;
using Robotics.Application.Identity;

namespace Robotics.Application.Assets;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OemField(string Key,string Label,string Type,string Value,string? Unit=null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OemSignal(string Key,string Label,string Protocol,string SourceRef,string Unit,string Settings);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OemChange(Guid ProfileRevision,Guid? Version,string Action,string Reference,
    OemField[]? Parameters=null,OemSignal[]? Signals=null);
public sealed record OemDocument(OemField[] Parameters,OemSignal[] Signals);
public sealed record OemRevision(Guid Id,int Revision,string State,string Reference,OemField[] Parameters,OemSignal[] Signals,
    Guid CreatedBy,DateTimeOffset CreatedAt,Guid? ApprovedBy,DateTimeOffset? ApprovedAt,string? ApprovalReference,
    Guid UpdatedBy,DateTimeOffset UpdatedAt,string? ClosureReference);
public sealed record OemRegistry(Guid ProfileId,Guid? ProfileRevision,string? Manufacturer,string? Model,Guid? Version,
    OemRevision? Active,OemRevision? Draft,OemRevision[] History,string[] AllowedActions,bool CanExport);
public sealed record OemExport(Guid ProfileId,Guid ProfileRevision,string Manufacturer,string Model,int Revision,
    string Reference,string ApprovalReference,OemField[] Parameters,OemSignal[] Signals)
{
    public int SchemaVersion=>1;
    public string Kind=>"oem-documentation";
    public bool ReadOnly=>true;
}

public interface IOemRegistry
{
    Task<OemRegistry> ReadAsync(SessionPrincipal actor,Guid profile,CancellationToken ct);
    Task<SavedIdentity> ChangeAsync(SessionPrincipal actor,Guid profile,OemChange change,CancellationToken ct);
    Task<OemExport> ExportAsync(SessionPrincipal actor,Guid profile,CancellationToken ct);
}

public static class OemRules
{
    private static readonly JsonDocumentOptions JsonOptions=new(){MaxDepth=8,AllowDuplicateProperties=false};
    public static string[] Actions(bool writable,Guid actor,OemRevision? draft,OemRevision? active)
    {
        if(!writable)return [];
        if(draft is null)return active is null?["save"]:["save","retire"];
        return actor==draft.CreatedBy?["save","discard"]:["save","approve","discard"];
    }

    public static OemChange Validate(OemChange change)
    {
        if(change.ProfileRevision==Guid.Empty || change.Version==Guid.Empty ||
           change.Action is not ("save" or "approve" or "discard" or "retire"))
            throw new ArgumentException("Invalid OEM configuration action or version.");
        var reference=IdentityRules.Name(change.Reference,120);
        if(change.Action!="save")
        {
            if(change.Parameters is not null || change.Signals is not null || change.Version is null)
                throw new ArgumentException("A review must reference a saved configuration.");
            return change with {Reference=reference};
        }
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fields=change.Parameters??[];
        var signals=change.Signals??[];
        if(fields.Length>128 || signals.Length>128 || fields.Length+signals.Length==0)
            throw new ArgumentException("Supply at least one entry, up to 128 parameters and 128 signals.");
        var normalizedFields=fields.Select(f=>{
            ArgumentNullException.ThrowIfNull(f);
            var key=Key(f.Key,64,keys);
            if(string.IsNullOrWhiteSpace(f.Value)||f.Value.Length>4096||f.Value.Contains('\0'))
                throw new ArgumentException("Supply a value of up to 4096 characters.");
            switch(f.Type)
            {
                case "text": break;
                case "boolean" when f.Value is "true" or "false": break;
                case "number": ValidateJson(f.Value,JsonValueKind.Number); break;
                case "json": ValidateJson(f.Value,null); break;
                default: throw new ArgumentException("Invalid parameter type or value.");
            }
            return f with{Key=key,Label=IdentityRules.Name(f.Label,120),
                Unit=string.IsNullOrWhiteSpace(f.Unit)?null:IdentityRules.Name(f.Unit,32)};
        }).ToArray();
        var normalizedSignals=signals.Select(s=>{
            ArgumentNullException.ThrowIfNull(s);
            ValidateJson(s.Settings,JsonValueKind.Object);
            return s with{Key=Key(s.Key,64,keys),Label=IdentityRules.Name(s.Label,120),
                Protocol=Key(s.Protocol,40,null),SourceRef=IdentityRules.Name(s.SourceRef,120),Unit=IdentityRules.Name(s.Unit,32)};
        }).ToArray();
        if(normalizedSignals.DistinctBy(s=>(s.Protocol.ToLowerInvariant(),s.SourceRef)).Count()!=signals.Length)
            throw new ArgumentException("Signal sources must be unique within a protocol.");
        var data=new OemDocument(normalizedFields,normalizedSignals);
        if(JsonSerializer.SerializeToUtf8Bytes(data).Length>65536)
            throw new ArgumentException("OEM configuration exceeds 64 KiB.");
        return change with {Parameters=normalizedFields,Signals=normalizedSignals,Reference=reference};
    }

    private static string Key(string value,int limit,HashSet<string>? keys)
    {
        var key=IdentityRules.Name(value,limit);
        if(!char.IsAsciiLetter(key[0]) || key.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('.' or '-' or '_'))
            || (keys is not null && (!keys.Add(key)||Sensitive(key))))
            throw new ArgumentException("Use unique, non-credential OEM keys starting with a letter.");
        return key;
    }

    private static bool Sensitive(string name)=>string.Concat(name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant()
        is "password" or "secret" or "token" or "accesstoken" or "refreshtoken" or "apikey" or "privatekey"
           or "credential" or "credentials" or "connectionstring" or "authorization";

    // Preserve JSON and decimal text without coercion to browser or binary floating-point values.
    private static void ValidateJson(string value,JsonValueKind? expected)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>4096)throw new ArgumentException("Invalid OEM JSON size.");
        try
        {
            using var doc=JsonDocument.Parse(value,JsonOptions);
            if(expected.HasValue && doc.RootElement.ValueKind!=expected || Restricted(doc.RootElement))
                throw new ArgumentException("Check the data type and remove credential fields.");
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException)
        { throw new ArgumentException("Use valid JSON with unique properties and at most eight levels."); }
    }

    private static bool Restricted(JsonElement element)=>element.ValueKind switch {
        JsonValueKind.Object=>element.EnumerateObject().Any(p=>Sensitive(p.Name)||Restricted(p.Value)),
        JsonValueKind.Array=>element.EnumerateArray().Any(Restricted),
        _=>false
    };
}
