using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001300_AdvisoryMonitoring")]
public sealed class AdvisoryMonitoring:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE advisory_rules(
        id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
        channel_id uuid NOT NULL, approved_revision uuid NOT NULL, name varchar(200) NOT NULL,
        direction varchar(8) NOT NULL CHECK(direction IN ('above','below')),
        threshold double precision NOT NULL CHECK(threshold > '-Infinity'::float8 AND threshold < 'Infinity'::float8),
        severity varchar(12) NOT NULL CHECK(severity IN ('notice','warning')),
        lifecycle varchar(12) NOT NULL CHECK(lifecycle IN ('active','retired')),
        triggered boolean NOT NULL DEFAULT false, last_observed_at timestamptz,
        created_by uuid NOT NULL, created_at timestamptz NOT NULL, updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
        UNIQUE(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,channel_id,approved_revision) REFERENCES observation_channels(organization_id,workspace_id,id,approved_revision),
        FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id)
      );
      CREATE INDEX ix_advisory_rules_channel ON advisory_rules(channel_id,lifecycle);
      CREATE TABLE advisory_events(
        id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL, rule_id uuid NOT NULL,
        observation_id uuid NOT NULL, observed_at timestamptz NOT NULL, value double precision NOT NULL,
        created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
        acknowledged_by uuid, acknowledgment varchar(500), acknowledged_at timestamptz,
        UNIQUE(rule_id,observation_id),
        FOREIGN KEY(organization_id,workspace_id,rule_id) REFERENCES advisory_rules(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,acknowledged_by) REFERENCES actors(organization_id,workspace_id,id),
        CHECK((acknowledged_by IS NULL AND acknowledgment IS NULL AND acknowledged_at IS NULL) OR
              (acknowledged_by IS NOT NULL AND acknowledgment IS NOT NULL AND acknowledged_at IS NOT NULL))
      );
      CREATE INDEX ix_advisory_events_scope ON advisory_events(organization_id,workspace_id,created_at,id);
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM advisory_rules) THEN RAISE EXCEPTION 'Downgrade would discard advisory monitoring evidence'; END IF; END $$;
      DROP TABLE advisory_events; DROP TABLE advisory_rules;
      """);
}
