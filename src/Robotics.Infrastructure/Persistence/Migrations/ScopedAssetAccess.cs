using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000400_ScopedAssetAccess")]
public sealed class ScopedAssetAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- A null partner identifies restricted internal staff. Classification depends
        -- on the account row, never on whether there is a service partner attached.
        ALTER TABLE partner_accounts ALTER COLUMN partner_id DROP NOT NULL;
        -- Null preserves existing whole-site grants. An empty list denies every asset.
        ALTER TABLE partner_sites ADD COLUMN asset_ids uuid[] NULL,
            ADD CONSTRAINT ck_partner_site_assets CHECK (asset_ids IS NULL OR
                (cardinality(asset_ids) <= 256 AND array_position(asset_ids, NULL) IS NULL));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM partner_sites WHERE asset_ids IS NOT NULL)
               OR EXISTS(SELECT 1 FROM partner_accounts WHERE partner_id IS NULL) THEN
                RAISE EXCEPTION 'Downgrade would remove asset or internal account restrictions';
            END IF;
        END $$;
        ALTER TABLE partner_sites DROP COLUMN asset_ids;
        ALTER TABLE partner_accounts ALTER COLUMN partner_id SET NOT NULL;
        """);
}
