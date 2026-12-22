using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222001000_ScopedAuditExportIndex")]
public sealed class ScopedAuditExportIndex : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE INDEX ix_registry_audit_scope_time ON registry_audit_events(organization_id,workspace_id,occurred_at,id);
        CREATE INDEX ix_identity_audit_scope_time_id ON identity_events(organization_id,workspace_id,occurred_at,id);
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP INDEX ix_registry_audit_scope_time; DROP INDEX ix_identity_audit_scope_time_id;
        """);
}
