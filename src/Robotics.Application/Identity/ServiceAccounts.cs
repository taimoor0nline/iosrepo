namespace Robotics.Application.Identity;

public sealed record CreateServiceAccount(string Username, string DisplayName, Guid RoleId);
public sealed record RotateServiceCredential(Guid Version);

public sealed record ServiceCredential(Guid Id, Guid Version, string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"Service credential for {Id} expiring {ExpiresAt:O}";
}

public interface IServiceAccounts
{
    Task<ServiceCredential> CreateAsync(SessionPrincipal admin, CreateServiceAccount request, CancellationToken ct);
    Task<ServiceCredential> RotateAsync(SessionPrincipal admin, Guid id, Guid version, CancellationToken ct);
    Task DisableAsync(SessionPrincipal admin, Guid id, Guid version, CancellationToken ct);
}

public static class ServiceAccountPolicy
{
    public static readonly TimeSpan CredentialLifetime = TimeSpan.FromDays(30);

    public static void ValidateRole(IEnumerable<string> permissions)
    {
        if (permissions.Any(p => p is not (Permissions.RegistryRead or Permissions.KinematicsUse)))
            throw new ArgumentException("Service roles can only read assets or use kinematics.", "roleId");
    }
}
