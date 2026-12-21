using System.Text.Json;
using System.Text.Json.Serialization;
using Robotics.Application.Assets;
using Robotics.Application.Edge;

namespace Robotics.Application.Integrations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SimvoraResultImport(Guid RunId, Guid ProjectId, Guid ProjectVersion, Guid ProfileRevision)
{
    public void Validate()
    {
        if (RunId == Guid.Empty || ProjectId == Guid.Empty || ProjectVersion == Guid.Empty || ProfileRevision == Guid.Empty)
            throw new ArgumentException("Run, project, project version and profile revision are required.");
    }
}

public static class SimvoraResultRules
{
    private sealed record Release(int SchemaVersion, string WorkspaceId, string ExternalOrganizationId, string ExternalUserId,
        Guid RunId, Guid SimulationId, int Revision, string CompletedAt, string Summary, string Outcome,
        string ResultSha256, string SourceKind);

    // Preserve only the bounded result contract as an artifact. An unexpected provider
    // field (for example a ticket or a private execution trace) must never be stored.
    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 3, PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, NumberHandling = JsonNumberHandling.Strict
    };

    public static ValidatedResultManifest Bind(SimvoraResultImport request, SimvoraMapping mapping, Guid actorId,
        byte[] bytes, DateTimeOffset now)
    {
        request.Validate();
        if (bytes.Length is < 1 or > StoredEvidenceRules.ManifestMaxBytes) throw new SimvoraProtocolException();
        try
        {
            var release = JsonSerializer.Deserialize<Release>(bytes, Wire) ?? throw new SimvoraProtocolException();
            if (release.SchemaVersion != 1 || release.WorkspaceId != mapping.ProviderWorkspaceId ||
                mapping.ExternalOrganizationId is null || release.ExternalOrganizationId != mapping.ExternalOrganizationId ||
                actorId == Guid.Empty || release.ExternalUserId != actorId.ToString("D") ||
                release.RunId != request.RunId || release.SimulationId == Guid.Empty || release.Revision < 1 ||
                release.SourceKind != "external-simulation" || release.Outcome is not ("pass" or "fail" or "blocked") ||
                string.IsNullOrWhiteSpace(release.Summary) || release.Summary.Length > 400 ||
                release.ResultSha256 is not { Length: 64 } || !release.ResultSha256.All(char.IsAsciiHexDigitLower))
                throw new SimvoraProtocolException();
            var completed = ObservationTime.Parse(release.CompletedAt);
            if (completed > now || completed == DateTimeOffset.MinValue) throw new SimvoraProtocolException();

            // The digest of the received release differs from the provider's digest
            // of the underlying run. Retain both, with separate meanings.
            var data = new EngineeringInput($"SIMVORA-{request.RunId:N}",
                $"Simvora simulation {release.SimulationId:D} revision {release.Revision}", request.RunId.ToString("D"),
                release.Summary, "sil", null, null, release.Outcome, StoredEvidenceRules.Digest(bytes), completed, "external-simulation");
            var validated = EngineeringRules.Validate("validation", data, now);
            return new(new(null, request.ProjectId, validated), request.ProfileRevision, bytes,
                "simulation-result.json", request.ProjectVersion);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new SimvoraProtocolException();
        }
    }
}
