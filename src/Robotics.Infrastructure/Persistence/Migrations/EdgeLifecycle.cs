using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000700_EdgeLifecycle")]
public sealed class EdgeLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrations) => migrations.Sql("""
        CREATE TABLE edge_credentials (
            edge_id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
            generation integer NOT NULL CHECK (generation > 0),
            state varchar(12) NOT NULL CHECK (state IN ('pending','active','revoked')),
            enrollment_digest bytea UNIQUE, enrollment_expires_at timestamptz,
            device_digest bytea UNIQUE, last_sequence bigint NOT NULL DEFAULT 0 CHECK (last_sequence >= 0),
            last_seen_at timestamptz, sampled_at timestamptz, quality varchar(12), device_status varchar(12),
            FOREIGN KEY (organization_id,workspace_id,edge_id)
                REFERENCES edges(organization_id,workspace_id,id) ON DELETE RESTRICT,
            CHECK ((state='pending' AND enrollment_digest IS NOT NULL AND enrollment_expires_at IS NOT NULL AND device_digest IS NULL)
                OR (state='active' AND enrollment_digest IS NULL AND enrollment_expires_at IS NULL AND device_digest IS NOT NULL)
                OR (state='revoked' AND enrollment_digest IS NULL AND enrollment_expires_at IS NULL AND device_digest IS NULL)),
            CHECK (enrollment_digest IS NULL OR octet_length(enrollment_digest)=32),
            CHECK (device_digest IS NULL OR octet_length(device_digest)=32),
            CHECK (quality IS NULL OR quality IN ('good','uncertain','bad')),
            CHECK (device_status IS NULL OR device_status IN ('ready','degraded'))
        );
        CREATE INDEX ix_edge_credentials_scope ON edge_credentials(organization_id,workspace_id,state);
        """);

    protected override void Down(MigrationBuilder migrations) => migrations.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM edge_credentials) THEN
                RAISE EXCEPTION 'Downgrade would discard enrollment and revocation evidence';
            END IF;
        END $$;
        DROP TABLE edge_credentials;
        """);
}
