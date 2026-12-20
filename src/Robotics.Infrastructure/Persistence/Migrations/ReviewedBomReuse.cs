using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001800_ReviewedBomReuse")]
public sealed class ReviewedBomReuse:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE engineering_records ADD COLUMN copied_from_id uuid, ADD COLUMN copy_reference varchar(120),
        ADD CONSTRAINT fk_bom_origin FOREIGN KEY(organization_id,workspace_id,copied_from_id) REFERENCES engineering_records(organization_id,workspace_id,id),
        ADD CONSTRAINT ck_bom_origin CHECK((copied_from_id IS NULL AND copy_reference IS NULL) OR (kind='bom' AND copied_from_id IS NOT NULL AND copy_reference IS NOT NULL));
      CREATE FUNCTION guard_bom_origin() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF ROW(NEW.copied_from_id,NEW.copy_reference) IS DISTINCT FROM ROW(OLD.copied_from_id,OLD.copy_reference)
          THEN RAISE EXCEPTION 'BOM reuse origin is immutable' USING ERRCODE='check_violation'; END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER bom_origin_guard BEFORE UPDATE ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_bom_origin();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE copied_from_id IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard BOM lineage'; END IF; END $$;
      DROP TRIGGER bom_origin_guard ON engineering_records;DROP FUNCTION guard_bom_origin();
      ALTER TABLE engineering_records DROP CONSTRAINT fk_bom_origin,DROP CONSTRAINT ck_bom_origin,DROP COLUMN copied_from_id,DROP COLUMN copy_reference;
      """);
}
