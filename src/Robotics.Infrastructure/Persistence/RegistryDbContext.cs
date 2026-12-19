using Microsoft.EntityFrameworkCore;
using Robotics.Domain.Assets;
using Robotics.Domain.Registry;

namespace Robotics.Infrastructure.Persistence;

public sealed class RegistryDbContext(DbContextOptions<RegistryDbContext> options) : DbContext(options)
{
    public DbSet<WorkspaceRecord> Workspaces => Set<WorkspaceRecord>();
    public DbSet<ActorRecord> Actors => Set<ActorRecord>();
    public DbSet<SiteRecord> Sites => Set<SiteRecord>();
    public DbSet<AssetRecord> Assets => Set<AssetRecord>();
    public DbSet<EquipmentProfileRecord> Profiles => Set<EquipmentProfileRecord>();
    public DbSet<EdgeRecord> Edges => Set<EdgeRecord>();
    public DbSet<RegistryAuditEvent> AuditEvents => Set<RegistryAuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => RegistryModelV1.Configure(modelBuilder);
}
