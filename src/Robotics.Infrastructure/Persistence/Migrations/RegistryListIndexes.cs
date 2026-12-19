using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000200_RegistryListIndexes")]
public sealed class RegistryListIndexes : Migration
{
    private static readonly string[] Tables = ["sites", "assets", "equipment_profiles", "edges"];
    private static readonly string[] Fields = ["created_at", "updated_at", "created_by", "updated_by"];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
        foreach (var field in Fields)
            migrationBuilder.Sql($"CREATE INDEX ix_{table}_{field} ON {table} (organization_id, workspace_id, {field}, id);");

        foreach (var table in new[] { "sites", "assets", "edges" })
            migrationBuilder.Sql($"CREATE INDEX ix_{table}_name ON {table} (organization_id, workspace_id, name, id);");

        migrationBuilder.Sql("""
            CREATE INDEX ix_assets_site ON assets (organization_id, workspace_id, site_id);
            CREATE INDEX ix_assets_status ON assets (organization_id, workspace_id, status, id);
            CREATE INDEX ix_edges_site ON edges (organization_id, workspace_id, site_id);
            CREATE INDEX ix_registry_audit_actor ON registry_audit_events (organization_id, workspace_id, actor_id);
            CREATE INDEX ix_registry_audit_target ON registry_audit_events (organization_id, workspace_id, target_id, occurred_at);
            CREATE INDEX ix_registry_audit_correlation ON registry_audit_events (organization_id, workspace_id, correlation_id);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
        foreach (var field in Fields)
            migrationBuilder.Sql($"DROP INDEX ix_{table}_{field};");
        foreach (var table in new[] { "sites", "assets", "edges" })
            migrationBuilder.Sql($"DROP INDEX ix_{table}_name;");
        migrationBuilder.Sql("""
            DROP INDEX ix_assets_site;
            DROP INDEX ix_assets_status;
            DROP INDEX ix_edges_site;
            DROP INDEX ix_registry_audit_actor;
            DROP INDEX ix_registry_audit_target;
            DROP INDEX ix_registry_audit_correlation;
            """);
    }
}
