using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001400_TelemetryRetention")]
public sealed class TelemetryRetention:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE telemetry_retention(
        id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL, channel_id uuid NOT NULL UNIQUE,
        retention_days integer NOT NULL CHECK(retention_days BETWEEN 8 AND 3650), enabled boolean NOT NULL,
        last_purge_at timestamptz, total_purged bigint NOT NULL DEFAULT 0 CHECK(total_purged>=0),
        created_by uuid NOT NULL, created_at timestamptz NOT NULL, updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
        FOREIGN KEY(organization_id,workspace_id,channel_id) REFERENCES observation_channels(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id)
      );
      CREATE INDEX ix_retention_scope ON telemetry_retention(organization_id,workspace_id,id);
      CREATE TABLE purged_observation_keys(
        channel_id uuid NOT NULL REFERENCES observation_channels(id), generation integer NOT NULL, sequence bigint NOT NULL,
        PRIMARY KEY(channel_id,generation,sequence)
      );
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM telemetry_retention) OR EXISTS(SELECT 1 FROM purged_observation_keys)
        THEN RAISE EXCEPTION 'Downgrade would discard retention configuration or receipt keys'; END IF; END $$;
      DROP TABLE purged_observation_keys;DROP TABLE telemetry_retention;
      """);
}
