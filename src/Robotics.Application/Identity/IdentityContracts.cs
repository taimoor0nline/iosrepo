using Robotics.Domain.Records;

namespace Robotics.Application.Identity;

public static class Permissions
{
    public const string RegistryRead = "registry.read";
    public const string IdentityManage = "identity.manage";
    public const string KinematicsUse = "kinematics.use";
    public const string EngineeringManage = "engineering.manage";
    public const string AdvisoryManage = "advisory.manage";
    public const string InvitationManage = "invitations.manage";

    public static IReadOnlyList<string> All { get; } =
        Array.AsReadOnly(new[] { RegistryRead, IdentityManage, KinematicsUse, EngineeringManage,
            AdvisoryManage, InvitationManage });
}

public sealed record SessionPrincipal(Guid ActorId, Guid SessionId, RecordScope Scope, string DisplayName,
    IReadOnlyList<string> Permissions, bool IsService = false, bool IsPartner = false)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission, StringComparer.Ordinal);
}
public sealed record IssuedSession(string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedSession);
}

public interface ILocalIdentity
{
    Task<IssuedSession?> SignInAsync(string? username, string? password, CancellationToken ct = default);
    Task<SessionPrincipal?> AuthenticateAsync(string? token, CancellationToken ct = default);
    Task RevokeAsync(SessionPrincipal principal, CancellationToken ct = default);
}

public interface IIdentityBootstrap
{
    Task BootstrapAsync(RecordScope scope, string username, string displayName, string password,
        CancellationToken ct = default);
}
