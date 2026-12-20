using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002000_ScheduledRetention")]
public sealed class ScheduledRetention:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE telemetry_retention ADD COLUMN schedule_enabled boolean NOT NULL DEFAULT false,
        ADD COLUMN evidence_hold boolean NOT NULL DEFAULT false, ADD COLUMN last_scheduled_at timestamptz,
        ADD COLUMN next_scheduled_at timestamptz,
        ADD CONSTRAINT ck_retention_schedule CHECK((schedule_enabled AND enabled AND next_scheduled_at IS NOT NULL) OR (NOT schedule_enabled AND next_scheduled_at IS NULL));
      CREATE INDEX ix_retention_due ON telemetry_retention(next_scheduled_at,id) WHERE schedule_enabled AND NOT evidence_hold;
      CREATE TABLE retention_schedule_runs(
        id uuid PRIMARY KEY, policy_id uuid NOT NULL REFERENCES telemetry_retention(id),
        policy_version uuid NOT NULL, run_at timestamptz NOT NULL, cutoff timestamptz NOT NULL,
        purged integer NOT NULL CHECK(purged BETWEEN 0 AND 10000)
      );
      CREATE INDEX ix_retention_run_policy ON retention_schedule_runs(policy_id,run_at DESC,id);
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM retention_schedule_runs) OR EXISTS(SELECT 1 FROM telemetry_retention WHERE schedule_enabled OR evidence_hold)
        THEN RAISE EXCEPTION 'Downgrade would discard schedule or evidence protection'; END IF; END $$;
      DROP TABLE retention_schedule_runs;DROP INDEX ix_retention_due;
      ALTER TABLE telemetry_retention DROP CONSTRAINT ck_retention_schedule,DROP COLUMN schedule_enabled,DROP COLUMN evidence_hold,DROP COLUMN last_scheduled_at,DROP COLUMN next_scheduled_at;
      """);
}
