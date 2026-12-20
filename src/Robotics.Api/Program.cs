using Microsoft.EntityFrameworkCore;
using Robotics.Api;
using Robotics.Api.Identity;
using Robotics.Infrastructure.Persistence;

var migrate = args.Contains("--migrate", StringComparer.Ordinal);
var bootstrap = args.Contains("--bootstrap-identity", StringComparer.Ordinal);
if (migrate && bootstrap) throw new InvalidOperationException("Run migration and identity bootstrap separately.");
await using var app = RoboticsWebApp.Build(args.Where(x => x != "--migrate" && x != "--bootstrap-identity").ToArray());
if (migrate)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<RegistryDbContext>().Database.MigrateAsync();
    return;
}
if (bootstrap)
{
    await app.BootstrapLocalIdentityAsync();
    return;
}
await app.RunAsync();
