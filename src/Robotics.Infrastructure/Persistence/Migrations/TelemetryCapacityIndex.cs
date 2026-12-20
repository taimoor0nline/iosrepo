using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002500_TelemetryCapacityIndex")]
public sealed class TelemetryCapacityIndex:Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE INDEX ix_observations_scope_receipt ON observations(organization_id,workspace_id,received_at,channel_id);
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("DROP INDEX ix_observations_scope_receipt;");
}
