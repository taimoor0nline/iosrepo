using System.Security.Cryptography;
using System.Text.Json;
using Robotics.Application.Edge;

namespace Robotics.Infrastructure.Edge;

public sealed class EdgeConfigurationSigner
{
    private readonly string? pem;
    private readonly TimeProvider clock;
    public bool Enabled => pem is not null;

    public EdgeConfigurationSigner(EdgeSettings settings, TimeProvider clock)
    {
        this.clock = clock;
        if (!settings.Enabled) return;
        if (string.IsNullOrWhiteSpace(settings.SigningKeyPath))
            throw new InvalidOperationException("Edge signing key path is required.");
        pem = File.ReadAllText(settings.SigningKeyPath);
        using var signer = Open();
        // Import and sign once at startup to reject public-only, wrong-curve and malformed keys.
        if (signer.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
            throw new InvalidOperationException("Edge signing key must be ECDSA P-256.");
        signer.SignData(Array.Empty<byte>(), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    private ECDsa Open()
    {
        var signer = ECDsa.Create();
        try { signer.ImportFromPem(pem!); return signer; }
        catch { signer.Dispose(); throw; }
    }

    public SignedEdgeConfiguration Sign(DeviceIdentity device, Guid? releaseId = null, int? releaseSequence = null, int leaseHours = 24, DateTimeOffset? issuedAt = null)
    {
        if (!Enabled) throw new InvalidOperationException("Edge is disabled.");
        var now = issuedAt ?? clock.GetUtcNow();
        var config = new EdgeConfiguration(1, device.DeviceId, device.OrganizationId, device.WorkspaceId,
            device.SiteId, device.Generation, "read-only", now, now.AddHours(leaseHours), 30, releaseId, releaseSequence);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(config, JsonSerializerOptions.Web);
        using var signer = Open();
        return new(Convert.ToBase64String(bytes),
            Convert.ToBase64String(signer.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
    }
}
