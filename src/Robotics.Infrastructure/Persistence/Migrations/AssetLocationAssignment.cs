using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001900_AssetLocationAssignment")]
public sealed class AssetLocationAssignment:Migration
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)=>RegistryModelV2.Configure(modelBuilder);
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE assets ADD COLUMN location_id uuid,
          ADD CONSTRAINT fk_assets_location FOREIGN KEY(organization_id,workspace_id,site_id,location_id)
            REFERENCES asset_locations(organization_id,workspace_id,site_id,id) ON DELETE RESTRICT;
        CREATE INDEX ix_assets_location ON assets(organization_id,workspace_id,location_id,id);
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM assets WHERE location_id IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard assigned asset locations'; END IF; END $$;
        DROP INDEX ix_assets_location;
        ALTER TABLE assets DROP CONSTRAINT fk_assets_location,DROP COLUMN location_id;
        """);
}
