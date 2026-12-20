using System.Security.Cryptography;
using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Application.Assets;

public sealed record AttachEvidence(Guid Version,string FileName,string Base64);
public sealed record EvidenceVerification(Guid RecordId,string State,string? FileName,int? Size,string? DeclaredDigest,string? StoredDigest,
    Guid? AttachedBy,DateTimeOffset? AttachedAt);
public sealed record EvidenceDownload(string FileName,string Digest,string Base64);
public static class StoredEvidenceRules
{
    public const int MaxBytes=1024*1024;
    public const int ManifestMaxBytes=16384;
    public const int MaxRequestBytes=1536*1024;
    public const int WorkspaceQuotaBytes=64*1024*1024;
    public static string Kind(string kind)=>kind is "validation" or "firmware"?kind:throw new KeyNotFoundException();
    public static byte[] Decode(string? base64,int maxBytes=MaxBytes)
    {
        if(string.IsNullOrEmpty(base64)||base64.Length>((maxBytes+2)/3)*4)throw new ArgumentException("Evidence is empty or exceeds the allowed byte limit.");
        byte[] bytes;
        try {bytes=Convert.FromBase64String(base64);}catch(FormatException){throw new ArgumentException("Invalid evidence encoding.");}
        if(bytes.Length<1||bytes.Length>maxBytes)throw new ArgumentException("Evidence is empty or exceeds the allowed byte limit.");
        return bytes;
    }
    public static string Digest(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string FileName(string name)
    {
        var n=IdentityRules.Name(name,100);
        if(n.Any(ch=>!char.IsAsciiLetterOrDigit(ch)&&ch is not ('.' or '-' or '_' or ' '))||n is "." or "..")
            throw new ArgumentException("Use a simple evidence filename.");
        return n;
    }
}
public interface IStoredEvidence
{
    Task<EvidenceVerification> VerifyAsync(RecordScope scope,string kind,Guid id,CancellationToken ct);
    Task<EvidenceDownload> DownloadAsync(RecordScope scope,string kind,Guid id,CancellationToken ct);
    Task<SavedIdentity> AttachAsync(SessionPrincipal actor,string kind,Guid id,AttachEvidence request,CancellationToken ct);
}
