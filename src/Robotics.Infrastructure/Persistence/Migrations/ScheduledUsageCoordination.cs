using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000700_ScheduledUsageCoordination")]
public sealed class ScheduledUsageCoordination : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE scheduled_usage_coordination (
            singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
            next_offset integer NOT NULL DEFAULT 0 CHECK (next_offset >= 0),
            next_eligible_at timestamptz NOT NULL DEFAULT '-infinity',
            lease_token uuid,
            lease_until timestamptz,
            last_started_at timestamptz,
            last_finished_at timestamptz,
            last_outcome text NOT NULL DEFAULT 'idle'
                CHECK (last_outcome IN ('idle','running','finished','workspace-error','cancelled','deadline')),
            CHECK ((lease_token IS NULL) = (lease_until IS NULL))
        );
        INSERT INTO scheduled_usage_coordination(singleton) VALUES(true);
        """);

    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("DROP TABLE scheduled_usage_coordination;");
}
