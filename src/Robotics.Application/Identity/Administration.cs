namespace Robotics.Application.Identity;

public sealed record CreateUser(string Username, string DisplayName, string Password, Guid RoleId)
{
    public override string ToString() => nameof(CreateUser);
}
public sealed record EditUser(string DisplayName, Guid RoleId, bool? Enabled, Guid Version);
public sealed record EditProfile(string DisplayName, Guid Version);
public sealed record CreateRole(string Name, string[] Permissions);
public sealed record EditRole(string Name, string[] Permissions, Guid Version);
public sealed record SavedIdentity(Guid Id, Guid Version);
public sealed record IdentityTemplate(string Name, IReadOnlyList<string> Permissions);

public static class IdentityRules
{
    public static IReadOnlyList<IdentityTemplate> Templates { get; } =
    [
        new("Super Administrator", Permissions.All),
        new("Organization Administrator", Permissions.All),
        new("Site Manager", [Permissions.RegistryRead]),
        new("Retrofit Engineer", [Permissions.RegistryRead]),
        new("Robotics Engineer", [Permissions.RegistryRead, Permissions.KinematicsUse]),
        new("Maintenance Engineer", [Permissions.RegistryRead]),
        new("Operator", [Permissions.RegistryRead]),
        new("Researcher", [Permissions.RegistryRead, Permissions.KinematicsUse]),
        new("Viewer", [Permissions.RegistryRead])
    ];

    public static string Name(string value, int limit = 200)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        value = value.Trim();
        if (value.Length > limit || value.Any(char.IsControl))
            throw new ArgumentException("Invalid name.", nameof(value));
        return value;
    }

    public static string[] Grants(string[] permissions)
    {
        if (permissions is null || permissions.Length > Permissions.All.Count ||
            permissions.Any(p => !Permissions.All.Contains(p)) || permissions.Distinct().Count() != permissions.Length)
            throw new ArgumentException("Unknown or repeated permission.", nameof(permissions));
        return permissions.Order(StringComparer.Ordinal).ToArray();
    }
}

public sealed class IdentityConflictException : Exception;

public interface IUserAdministration
{
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor, CreateUser request, CancellationToken ct);
    Task<SavedIdentity> UpdateAsync(SessionPrincipal actor, Guid id, EditUser request, CancellationToken ct);
    Task<SavedIdentity> ProfileAsync(SessionPrincipal actor, EditProfile request, CancellationToken ct);
    Task<SavedIdentity> UnlockAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct);
    Task DeleteAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct);
}

public interface IRoleAdministration
{
    Task<SavedIdentity> CreateAsync(SessionPrincipal actor, CreateRole request, CancellationToken ct);
    Task<SavedIdentity> UpdateAsync(SessionPrincipal actor, Guid id, EditRole request, CancellationToken ct);
    Task DeleteAsync(SessionPrincipal actor, Guid id, Guid version, CancellationToken ct);
}
