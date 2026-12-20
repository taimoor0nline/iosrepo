using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000800_ObservationChannels")]
public sealed class ObservationChannels : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE assets ADD CONSTRAINT ak_assets_scope_site UNIQUE(organization_id,workspace_id,site_id,id);
        ALTER TABLE edges ADD CONSTRAINT ak_edges_scope_site UNIQUE(organization_id,workspace_id,site_id,id);
        CREATE TABLE observation_channels (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL, site_id uuid NOT NULL,
            asset_id uuid NOT NULL, gateway_id uuid NOT NULL,
            code varchar(64) NOT NULL, name varchar(200) NOT NULL, protocol varchar(16) NOT NULL,
            source_ref varchar(120) NOT NULL, unit varchar(32) NOT NULL, source_kind varchar(12) NOT NULL,
            min_interval_seconds integer NOT NULL CHECK(min_interval_seconds BETWEEN 1 AND 3600),
            lifecycle varchar(12) NOT NULL CHECK(lifecycle IN ('draft','approved','retired')),
            approval_reference varchar(120), approved_revision uuid,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL, updated_by uuid NOT NULL, updated_at timestamptz NOT NULL,
            version uuid NOT NULL,
            UNIQUE(organization_id,workspace_id,code),
            UNIQUE(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,site_id,asset_id) REFERENCES assets(organization_id,workspace_id,site_id,id) ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,site_id,gateway_id) REFERENCES edges(organization_id,workspace_id,site_id,id) ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id),
            CHECK(protocol IN ('opc-ua','modbus-tcp','mqtt')),
            CHECK(source_kind IN ('fixture','measured')),
            CHECK(source_ref ~ '^[A-Za-z0-9_.-]+$'),
            CHECK((approval_reference IS NULL) = (approved_revision IS NULL)),
            CHECK(lifecycle <> 'draft' OR approved_revision IS NULL),
            CHECK(lifecycle <> 'approved' OR approved_revision = version AND approved_revision IS NOT NULL),
            CHECK(updated_at >= created_at)
        );
        CREATE INDEX ix_channels_gateway ON observation_channels(organization_id,workspace_id,gateway_id,lifecycle);
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN
          IF EXISTS(SELECT 1 FROM observation_channels) THEN
              RAISE EXCEPTION 'Downgrade would discard observation approvals';
          END IF;
        END $$;
        DROP TABLE observation_channels;
        ALTER TABLE edges DROP CONSTRAINT ak_edges_scope_site;
        ALTER TABLE assets DROP CONSTRAINT ak_assets_scope_site;
        """);
}
