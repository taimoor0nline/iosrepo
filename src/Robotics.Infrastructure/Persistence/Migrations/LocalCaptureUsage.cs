using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220003300_LocalCaptureUsage")]
public sealed class LocalCaptureUsage:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE simulation_capture_usage(
        id uuid PRIMARY KEY,organization_id uuid NOT NULL,workspace_id uuid NOT NULL,
        actor_id uuid NOT NULL,asset_id uuid NOT NULL,channel_id uuid NOT NULL,
        source_kind varchar(12) NOT NULL CHECK(source_kind IN ('fixture','measured')),
        samples integer NOT NULL CHECK(samples BETWEEN 1 AND 10000),generated_at timestamptz NOT NULL,
        FOREIGN KEY(organization_id,workspace_id,actor_id) REFERENCES actors(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,asset_id) REFERENCES assets(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,channel_id) REFERENCES observation_channels(organization_id,workspace_id,id)
      );
      CREATE INDEX ix_capture_usage_scope_time ON simulation_capture_usage(organization_id,workspace_id,generated_at);
      CREATE FUNCTION guard_capture_usage() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        RAISE EXCEPTION 'Local usage receipts are immutable' USING ERRCODE='check_violation';
      END $$;
      CREATE TRIGGER capture_usage_guard BEFORE UPDATE OR DELETE ON simulation_capture_usage FOR EACH ROW EXECUTE FUNCTION guard_capture_usage();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM simulation_capture_usage) THEN RAISE EXCEPTION 'Downgrade would discard local usage receipts'; END IF; END $$;
      DROP TABLE simulation_capture_usage;DROP FUNCTION guard_capture_usage();
      """);
}
