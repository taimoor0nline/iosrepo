using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000900_ObservationHistory")]
public sealed class ObservationHistory : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE observation_channels ADD CONSTRAINT ak_channels_revision UNIQUE(organization_id,workspace_id,id,approved_revision);
        CREATE TABLE observations (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
            channel_id uuid NOT NULL, approved_revision uuid NOT NULL,
            generation integer NOT NULL CHECK(generation>0), sequence bigint NOT NULL CHECK(sequence>0),
            observed_at timestamptz NOT NULL, received_at timestamptz NOT NULL,
            value double precision NOT NULL CHECK(value > '-Infinity'::float8 AND value < 'Infinity'::float8),
            quality varchar(12) NOT NULL CHECK(quality IN ('good','uncertain','bad')),
            UNIQUE(channel_id,generation,sequence),
            FOREIGN KEY(organization_id,workspace_id,channel_id,approved_revision) REFERENCES observation_channels(organization_id,workspace_id,id,approved_revision) ON DELETE RESTRICT
        );
        CREATE INDEX ix_observations_channel_time ON observations(channel_id,observed_at);
        CREATE INDEX ix_observations_scope_time ON observations(organization_id,workspace_id,observed_at,id);
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM observations) THEN RAISE EXCEPTION 'Downgrade would discard telemetry history'; END IF;
        END $$;
        DROP TABLE observations;
        ALTER TABLE observation_channels DROP CONSTRAINT ak_channels_revision;
        """);
}
