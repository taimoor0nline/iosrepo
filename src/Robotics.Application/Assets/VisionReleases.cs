using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Domain.Records;

namespace Robotics.Application.Assets;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveVisionRelease(string Manifest, Guid? Version = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VisionTransition(Guid Version, string Action, string Reference);

public sealed record VisionReleaseEntry(Guid Id, Guid ProjectId, Guid ProfileRevision, string ProjectCode,
    int Revision, string ReleaseReference, string ModelId, string ModelVersion, string CameraId,
    DateTimeOffset ValidUntil, string ManifestSha256, string Status, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    string? ApprovalReference, string DecisionReference, Guid CreatedBy, DateTimeOffset CreatedAt, Guid UpdatedBy,
    DateTimeOffset UpdatedAt, Guid Version) : IDirectoryEntry;
public sealed record VisionReleaseDetail(VisionReleaseEntry Release, string Manifest, string[] AllowedActions);
public sealed record ActiveVisionSelection(Guid Id, string Manifest, string ManifestSha256);

public interface IVisionReleases
{
    Task<PageResult<VisionReleaseEntry>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct);
    Task<VisionReleaseDetail?> FindAsync(SessionPrincipal actor, Guid id, CancellationToken ct);
    Task<SavedIdentity> SaveAsync(SessionPrincipal actor, Guid? id, SaveVisionRelease request, CancellationToken ct);
    Task<SavedIdentity> TransitionAsync(SessionPrincipal actor, Guid id, VisionTransition request, CancellationToken ct);
    Task<ActiveVisionSelection> SelectionAsync(SessionPrincipal actor, Guid id, CancellationToken ct);
}

public sealed record VisionManifest(Guid ProjectId, Guid ProfileRevision, int Revision, string ReleaseReference,
    string ModelId, string ModelVersion, string CameraId, DateTimeOffset ValidUntil, string Sha256);

public static class VisionReleaseRules
{
    public const int MaxManifestBytes = 8192;
    public static readonly string[] States = ["draft", "submitted", "approved", "active", "superseded", "revoked"];
    private static readonly string[] Fields = ["schemaVersion","revision","releaseReference","approvalReference","validUntil","inputSha256",
        "cameraConfigSha256","projectId","profileRevision","providerId","modelId","modelVersion","cameraId","consentReference",
        "modelSha256","sourceKind","selectedAt","datasetReference","labelReviewReference","minimums"];
    private static Dictionary<string, JsonElement> Object(JsonElement element, string[] fields)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new ArgumentException("Expected an exact selection object.");
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var value in element.EnumerateObject())
            if (!fields.Contains(value.Name, StringComparer.Ordinal) || !values.TryAdd(value.Name, value.Value))
                throw new ArgumentException("Unexpected or duplicate selection field.");
        if (values.Count != fields.Length) throw new ArgumentException("Missing selection field.");
        return values;
    }
    private static string String(JsonElement e) => e.ValueKind == JsonValueKind.String && e.GetString() is {} value
        ? value : throw new ArgumentException("Expected a selection string.");
    private static int Int(JsonElement e, int max) => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var i) && i >= 1 && i <= max
        ? i : throw new ArgumentException("Invalid selection integer.");
    public static string Reference(string? value) =>
        value is not null && Regex.IsMatch(value, @"\A[A-Za-z0-9_.:-]{1,120}\z", RegexOptions.CultureInvariant)
            ? value : throw new ArgumentException("Expected a bounded reference.");
    private static string Digest(JsonElement e) => Regex.IsMatch(String(e), @"\A[a-f0-9]{64}\z", RegexOptions.CultureInvariant)
        ? String(e) : throw new ArgumentException("Invalid selection digest.");
    private static Guid Identifier(JsonElement e) =>
        Guid.TryParseExact(String(e), "D", out var id) && id != Guid.Empty && id.ToString("D") == String(e)
            ? id : throw new ArgumentException("Invalid selection identifier.");
    private static DateTimeOffset Utc(JsonElement e)
    {
        var s = String(e);
        return Regex.IsMatch(s, @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,6})?Z\z")
            && DateTimeOffset.TryParse(s,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var value) && value.Offset == TimeSpan.Zero
            ? value : throw new ArgumentException("Invalid selection UTC timestamp.");
    }
    public static VisionManifest Parse(string? manifest, DateTimeOffset now)
    {
        if (manifest is null || Encoding.UTF8.GetByteCount(manifest) is < 1 or > MaxManifestBytes)
            throw new ArgumentException("Selection JSON must be at most 8192 UTF-8 bytes.");
        try
        {
            using var doc = JsonDocument.Parse(manifest, new JsonDocumentOptions { MaxDepth = 5 });
            var p = Object(doc.RootElement, Fields);
            Int(p["schemaVersion"],1);
            var rev = Int(p["revision"],int.MaxValue);
            if (String(p["sourceKind"]) != "held-out") throw new ArgumentException("Only qualified held-out selection manifests are accepted.");
            var selected = Utc(p["selectedAt"]); var valid = Utc(p["validUntil"]);
            if (selected > now || valid <= now || (valid-selected) > TimeSpan.FromDays(30))
                throw new ArgumentException("Selection is expired or outside the qualified consent window.");
            foreach (var key in new[]{"releaseReference","approvalReference","providerId","modelId","modelVersion","cameraId","consentReference","datasetReference","labelReviewReference"})
                Reference(String(p[key]));
            Digest(p["modelSha256"]);
            if (p["cameraConfigSha256"].ValueKind != JsonValueKind.Null) Digest(p["cameraConfigSha256"]);
            foreach(var hash in Object(p["inputSha256"],["config","plan","labels","reports"]).Values) Digest(hash);
            var min = Object(p["minimums"],["minSamplesPerClass","minAccuracyBps","minCoverageBps","minPassRecallBps","minFailRecallBps"]);
            foreach(var pair in min) Int(pair.Value,pair.Key=="minSamplesPerClass"?5000:10000);
            return new(Identifier(p["projectId"]),Identifier(p["profileRevision"]),rev,String(p["releaseReference"]),
                String(p["modelId"]),String(p["modelVersion"]),String(p["cameraId"]),valid,
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest))));
        }
        catch (JsonException) { throw new ArgumentException("Invalid selection JSON."); }
    }
    public static string[] Actions(VisionReleaseEntry release, Guid actor, DateTimeOffset now)
    {
        if (release.Status == "revoked") return [];
        if (release.ValidUntil <= now) return ["revoke"];
        return release.Status switch
        {
            "draft" when release.CreatedBy == actor => ["edit","submit","revoke"],
            "submitted" when release.CreatedBy != actor => ["approve","revoke"],
            "approved" => ["activate","revoke"],
            "superseded" => ["rollback","revoke"],
            _ => ["revoke"]
        };
    }
}
