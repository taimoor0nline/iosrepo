namespace Robotics.Application.Identity;

public sealed record CreateUser(string Username, string DisplayName, string Password, Guid RoleId,
    Guid[]? AdditionalRoleIds = null)
{
    public override string ToString() => nameof(CreateUser);
}
public sealed record EditUser(string DisplayName, Guid RoleId, bool? Enabled, Guid Version,
    Guid[]? AdditionalRoleIds = null);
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
        new("Retrofit Engineer", [Permissions.RegistryRead, Permissions.EngineeringManage]),
        new("Robotics Engineer", [Permissions.RegistryRead, Permissions.EngineeringManage, Permissions.KinematicsUse]),
        new("Maintenance Engineer", [Permissions.RegistryRead, Permissions.AdvisoryManage]),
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

    public static Guid[] AdditionalRoles(Guid roleId, Guid[]? additionalRoleIds)
    {
        if (roleId == Guid.Empty) throw new ArgumentException("Role required.", nameof(roleId));
        var ids = additionalRoleIds ?? [];
        if (ids.Length > 31 || ids.Contains(Guid.Empty) || ids.Contains(roleId) || ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("Specify up to 31 distinct additional roles.", nameof(additionalRoleIds));
        return ids;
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
