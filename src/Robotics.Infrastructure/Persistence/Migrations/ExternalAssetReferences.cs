using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001600_ExternalAssetReferences")]
public sealed class ExternalAssetReferences:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE external_asset_references(
        id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL, asset_id uuid NOT NULL,
        system_type varchar(12) NOT NULL CHECK(system_type IN ('eam','cmms','erp','scada','simvora','perception')),
        system_name varchar(120) NOT NULL, external_id varchar(200) NOT NULL, reference varchar(200) NOT NULL,
        lifecycle varchar(12) NOT NULL CHECK(lifecycle IN ('active','retired')),
        created_by uuid NOT NULL, created_at timestamptz NOT NULL, updated_by uuid NOT NULL, updated_at timestamptz NOT NULL,version uuid NOT NULL,
        FOREIGN KEY(organization_id,workspace_id,asset_id) REFERENCES assets(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id)
      );
      CREATE UNIQUE INDEX ux_external_reference ON external_asset_references(organization_id,workspace_id,system_type,system_name,external_id) WHERE lifecycle='active';
      CREATE INDEX ix_external_asset ON external_asset_references(organization_id,workspace_id,asset_id);
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM external_asset_references) THEN RAISE EXCEPTION 'Downgrade would discard external mappings'; END IF; END $$;
      DROP TABLE external_asset_references;
      """);
}
