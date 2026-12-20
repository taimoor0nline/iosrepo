using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Robotics.Domain.Assets;
using Robotics.Domain.Records;
using Robotics.Domain.Registry;

namespace Robotics.Infrastructure.Persistence;

// Frozen R02 schema mapping used by its migration snapshot. Future schema revisions
// must preserve this version and introduce a new mapping/snapshot.
internal static class RegistryModelV1
{
    public static void Configure(ModelBuilder model)
    {
        model.HasAnnotation("ProductVersion", "10.0.0");
        model.HasAnnotation("Relational:MaxIdentifierLength", 63);
        model.UseIdentityByDefaultColumns();

        var workspace = model.Entity<WorkspaceRecord>();
        workspace.ToTable("workspace_scopes");
        ScopeColumns(workspace);
        workspace.HasKey(x => new { x.OrganizationId, x.WorkspaceId }).HasName("pk_workspace_scopes");

        var actor = model.Entity<ActorRecord>();
        actor.ToTable("actors", t => t.HasCheckConstraint("ck_actors_kind", "kind IN (0, 1)"));
        ScopeColumns(actor);
        Id(actor);
        actor.Property(x => x.Kind).HasColumnName("kind").HasColumnType("integer").HasConversion<int>();
        Text(actor, nameof(ActorRecord.DisplayName), "display_name", 200);
        actor.HasKey(x => new { x.OrganizationId, x.WorkspaceId, x.Id }).HasName("pk_actors");
        Workspace(actor, "actors");

        var site = Audited<SiteRecord>(model, "sites");
        CodeName(site, "sites");

        var asset = Audited<AssetRecord>(model, "assets");
        asset.ToTable("assets", t => t.HasCheckConstraint("ck_assets_status", "status IN (0, 1, 2)"));
        CodeName(asset, "assets");
        asset.Ignore(x => x.LocationId);
        asset.Property(x => x.SiteId).HasColumnName("site_id").HasColumnType("uuid");
        asset.Property(x => x.Status).HasColumnName("status").HasColumnType("integer").HasConversion<int>();
        asset.HasOne<SiteRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.WorkspaceId, x.SiteId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_assets_site");
        asset.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.SiteId }).HasDatabaseName("ix_assets_site");
        asset.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.Status, x.Id }).HasDatabaseName("ix_assets_status");

        var profile = Audited<EquipmentProfileRecord>(model, "equipment_profiles");
        profile.ToTable("equipment_profiles", t => t.HasCheckConstraint("ck_profiles_revision", "revision > 0"));
        profile.Property(x => x.AssetId).HasColumnName("asset_id").HasColumnType("uuid");
        profile.Property(x => x.Revision).HasColumnName("revision").HasColumnType("integer");
        Text(profile, nameof(EquipmentProfileRecord.Name), "name", 200);
        profile.HasOne<AssetRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.WorkspaceId, x.AssetId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_equipment_profiles_asset");
        profile.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.AssetId, x.Revision })
            .IsUnique().HasDatabaseName("ux_equipment_profiles_revision");

        var edge = Audited<EdgeRecord>(model, "edges");
        CodeName(edge, "edges");
        edge.Property(x => x.SiteId).HasColumnName("site_id").HasColumnType("uuid");
        edge.HasOne<SiteRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.WorkspaceId, x.SiteId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.WorkspaceId, x.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_edges_site");
        edge.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.SiteId }).HasDatabaseName("ix_edges_site");

        var audit = model.Entity<RegistryAuditEvent>();
        audit.ToTable("registry_audit_events");
        Id(audit);
        ScopeColumns(audit);
        audit.HasKey(x => x.Id).HasName("pk_registry_audit_events");
        audit.Property(x => x.ActorId).HasColumnName("actor_id").HasColumnType("uuid");
        audit.Property(x => x.TargetId).HasColumnName("target_id").HasColumnType("uuid");
        Text(audit, nameof(RegistryAuditEvent.TargetType), "target_type", 80);
        Text(audit, nameof(RegistryAuditEvent.Action), "action", 16);
        audit.Property(x => x.Timestamp).HasColumnName("occurred_at").HasColumnType("timestamp with time zone");
        audit.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasColumnType("uuid");
        audit.HasOne<ActorRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.WorkspaceId, x.ActorId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_registry_audit_actor");
        audit.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.ActorId }).HasDatabaseName("ix_registry_audit_actor");
        audit.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.TargetId, x.Timestamp }).HasDatabaseName("ix_registry_audit_target");
        audit.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.CorrelationId }).HasDatabaseName("ix_registry_audit_correlation");
    }

    private static EntityTypeBuilder<T> Audited<T>(ModelBuilder model, string table) where T : AuditedRecord
    {
        var entity = model.Entity<T>();
        entity.HasBaseType((Type?)null);
        entity.ToTable(table, t => t.HasCheckConstraint($"ck_{table}_audit_time", "updated_at >= created_at"));
        Id(entity);
        ScopeColumns(entity);
        entity.HasKey(x => x.Id).HasName($"pk_{table}");
        entity.HasAlternateKey(x => new { x.OrganizationId, x.WorkspaceId, x.Id }).HasName($"ak_{table}_scope");
        Workspace(entity, table);

        entity.Property(x => x.CreatedBy).HasColumnName("created_by").HasColumnType("uuid");
        entity.Property(x => x.UpdatedBy).HasColumnName("updated_by").HasColumnType("uuid");
        entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
        entity.Property(x => x.Version).HasColumnName("version").HasColumnType("uuid").IsConcurrencyToken().ValueGeneratedNever();
        entity.HasOne<ActorRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.WorkspaceId, x.CreatedBy })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName($"fk_{table}_creator");
        entity.HasOne<ActorRecord>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.WorkspaceId, x.UpdatedBy })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName($"fk_{table}_updater");

        entity.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.CreatedAt, x.Id }).HasDatabaseName($"ix_{table}_created_at");
        entity.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.UpdatedAt, x.Id }).HasDatabaseName($"ix_{table}_updated_at");
        entity.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.CreatedBy, x.Id }).HasDatabaseName($"ix_{table}_created_by");
        entity.HasIndex(x => new { x.OrganizationId, x.WorkspaceId, x.UpdatedBy, x.Id }).HasDatabaseName($"ix_{table}_updated_by");
        return entity;
    }

    private static void Id<T>(EntityTypeBuilder<T> entity) where T : class =>
        entity.Property<Guid>("Id").HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();

    private static void ScopeColumns<T>(EntityTypeBuilder<T> entity) where T : class
    {
        entity.Property<Guid>("OrganizationId").HasColumnName("organization_id").HasColumnType("uuid").ValueGeneratedNever();
        entity.Property<Guid>("WorkspaceId").HasColumnName("workspace_id").HasColumnType("uuid").ValueGeneratedNever();
    }

    private static void Workspace<T>(EntityTypeBuilder<T> entity, string table) where T : class =>
        entity.HasOne<WorkspaceRecord>().WithMany()
            .HasForeignKey("OrganizationId", "WorkspaceId").OnDelete(DeleteBehavior.Restrict).HasConstraintName($"fk_{table}_workspace");

    private static void Text<T>(EntityTypeBuilder<T> entity, string property, string column, int length)
        where T : class =>
        entity.Property<string>(property).HasColumnName(column).HasColumnType($"character varying({length})")
            .HasMaxLength(length).IsRequired();

    private static void CodeName<T>(EntityTypeBuilder<T> entity, string table) where T : class
    {
        Text(entity, "Code", "code", 64);
        Text(entity, "Name", "name", 200);
        entity.HasIndex("OrganizationId", "WorkspaceId", "Code").IsUnique().HasDatabaseName($"ux_{table}_code");
        entity.HasIndex("OrganizationId", "WorkspaceId", "Name", "Id").HasDatabaseName($"ix_{table}_name");
    }
}
