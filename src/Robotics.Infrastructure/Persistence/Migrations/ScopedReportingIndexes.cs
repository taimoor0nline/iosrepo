using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261221003500_ScopedReportingIndexes")]
public sealed class ScopedReportingIndexes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE INDEX ix_channels_asset_lifecycle
            ON observation_channels (organization_id, workspace_id, asset_id, lifecycle)
            INCLUDE (id, source_kind, gateway_id);
        CREATE INDEX ix_open_advisories_rule
            ON advisory_events (organization_id, workspace_id, rule_id)
            WHERE acknowledged_by IS NULL;
        CREATE INDEX ix_active_projects_profile
            ON engineering_records (organization_id, workspace_id, profile_id)
            WHERE kind = 'project' AND lifecycle <> 'retired';
        CREATE INDEX ix_reviewed_validation_revision
            ON engineering_records (organization_id, workspace_id, project_id,
                test_case_id, test_case_version, category)
            INCLUDE (profile_id, profile_revision, outcome)
            WHERE kind = 'validation' AND lifecycle = 'reviewed';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP INDEX ix_reviewed_validation_revision;
        DROP INDEX ix_active_projects_profile;
        DROP INDEX ix_open_advisories_rule;
        DROP INDEX ix_channels_asset_lifecycle;
        """);
}
