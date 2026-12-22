using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222001300_EdgeReleaseRollback")]
public sealed class EdgeReleaseRollback : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE edge_configuration_releases ADD COLUMN restore_release_id uuid;
        ALTER TABLE edge_configuration_releases
            ADD CONSTRAINT uq_edge_release_generation UNIQUE(organization_id,workspace_id,edge_id,generation,id),
            ADD CONSTRAINT fk_edge_release_restore FOREIGN KEY(organization_id,workspace_id,edge_id,generation,restore_release_id)
                REFERENCES edge_configuration_releases(organization_id,workspace_id,edge_id,generation,id) ON DELETE RESTRICT,
            ADD CONSTRAINT ck_edge_release_restore_not_self CHECK(restore_release_id IS DISTINCT FROM id);
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN
          IF EXISTS(SELECT 1 FROM edge_configuration_releases WHERE restore_release_id IS NOT NULL) THEN
            RAISE EXCEPTION 'Downgrade would discard configuration rollback provenance';
          END IF;
        END $$;
        ALTER TABLE edge_configuration_releases DROP CONSTRAINT fk_edge_release_restore,
            DROP CONSTRAINT ck_edge_release_restore_not_self,DROP CONSTRAINT uq_edge_release_generation,
            DROP COLUMN restore_release_id;
        """);
}
