using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Api;
using Robotics.Api.Identity;
using Robotics.Application.Identity;
using Robotics.Application.Workspaces;
using Robotics.Domain.Records;
using Robotics.Infrastructure.Persistence;

var commands = args.Where(x => x is "--platform-admin-pin" or "--migrate" or "--bootstrap-identity" or "--recover-admin" or "--provision-workspace" or "--provision-commercial-workspace").ToArray();
if (commands.Length > 1) throw new InvalidOperationException("Run one maintenance command at a time.");
await using var app = RoboticsWebApp.Build(args.Where(x => !commands.Contains(x)).ToArray(),
    migrating: commands is ["--migrate"]);
if (commands.Length == 0)
{
    await app.RunAsync();
    return;
}

if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Registry")))
    throw new InvalidOperationException("Set ConnectionStrings__Registry before running maintenance commands.");
await using var scope = app.Services.CreateAsyncScope();
switch (commands[0])
{
    case "--migrate":
        await scope.ServiceProvider.GetRequiredService<RegistryDbContext>().Database.MigrateAsync();
        break;
    case "--bootstrap-identity":
        await app.BootstrapLocalIdentityAsync();
        break;
    case "--platform-admin-pin":
        // Host-only lookup. Printing a pin does not change any privileges or issue a session.
        await using (var lookup = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>().CreateCommand("""
            SELECT id, encode(sha256(password_salt),'hex') FROM identity_accounts
            WHERE organization_id=@org AND workspace_id=@work AND username=@username
              AND enabled AND deleted_at IS NULL AND password_salt IS NOT NULL
            """))
        {
            lookup.Parameters.AddWithValue("org", Guid.Parse(RequiredProvision("AXONFORGE_BOOTSTRAP_ORG")));
            lookup.Parameters.AddWithValue("work", Guid.Parse(RequiredProvision("AXONFORGE_BOOTSTRAP_WORKSPACE")));
            lookup.Parameters.AddWithValue("username", RequiredProvision("AXONFORGE_BOOTSTRAP_USERNAME").Trim().ToLowerInvariant());
            await using var result = await lookup.ExecuteReaderAsync();
            if (!await result.ReadAsync()) throw new InvalidOperationException("No active local user in the specified workspace.");
            Console.WriteLine($"{result.GetGuid(0):D}:{result.GetString(1)}");
        }
        break;
    case "--provision-workspace":
    case "--provision-commercial-workspace":
        static string RequiredProvision(string key) => Environment.GetEnvironmentVariable(key)
            ?? throw new InvalidOperationException($"Set {key} before provisioning.");
        var provisionScope = new RecordScope(Guid.Parse(RequiredProvision("AXONFORGE_BOOTSTRAP_ORG")),
            Guid.Parse(RequiredProvision("AXONFORGE_BOOTSTRAP_WORKSPACE")));
        if (commands[0] == "--provision-commercial-workspace" &&
            !scope.ServiceProvider.GetRequiredService<PlatformProvisioningPolicy>().Integrated)
            throw new InvalidOperationException("Configure a commercial tenant directory before provisioning.");
        await scope.ServiceProvider.GetRequiredService<IWorkspaceProvisioning>().ProvisionAsync(provisionScope,
            RequiredProvision("AXONFORGE_ORGANIZATION_NAME"),RequiredProvision("AXONFORGE_WORKSPACE_NAME"),
            RequiredProvision("AXONFORGE_BOOTSTRAP_USERNAME"),RequiredProvision("AXONFORGE_BOOTSTRAP_DISPLAY_NAME"),
            RequiredProvision("AXONFORGE_BOOTSTRAP_PASSWORD"));
        break;
    case "--recover-admin":
        if (Console.IsOutputRedirected)
            throw new InvalidOperationException("Run recovery at a private interactive console without output redirection.");
        static string Required(string key) => Environment.GetEnvironmentVariable(key)
            ?? throw new InvalidOperationException($"Set {key} before recovering access.");
        var workspace = new RecordScope(Guid.Parse(Required("AXONFORGE_RECOVERY_ORG")),
            Guid.Parse(Required("AXONFORGE_RECOVERY_WORKSPACE")));
        var recovery = scope.ServiceProvider.GetRequiredService<IOfflinePasswordRecovery>();
        var issued = await recovery.IssueOfflineAsync(workspace, Required("AXONFORGE_RECOVERY_USERNAME"));
        Console.WriteLine($"Single-use recovery token expiring {issued.ExpiresAt:O}");
        Console.WriteLine(issued.Token);
        break;
}
