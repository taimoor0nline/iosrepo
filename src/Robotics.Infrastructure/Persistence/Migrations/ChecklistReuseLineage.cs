using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220003000_ChecklistReuseLineage")]
public sealed class ChecklistReuseLineage:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE engineering_records DROP CONSTRAINT ck_bom_origin;
      ALTER TABLE engineering_records ADD CONSTRAINT ck_bom_origin CHECK((copied_from_id IS NULL AND copy_reference IS NULL) OR (kind IN ('bom','checklist') AND copied_from_id IS NOT NULL AND copy_reference IS NOT NULL));
      CREATE FUNCTION guard_requirement_origin() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF NEW.copied_from_id IS NOT NULL AND NOT EXISTS(
          SELECT 1 FROM engineering_records s WHERE s.organization_id=NEW.organization_id AND s.workspace_id=NEW.workspace_id
            AND s.id=NEW.copied_from_id AND s.kind=NEW.kind AND s.lifecycle='reviewed'
        ) THEN RAISE EXCEPTION 'Reuse requires a reviewed same-kind source' USING ERRCODE='check_violation'; END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER requirement_origin_guard BEFORE INSERT ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_requirement_origin();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE kind='checklist' AND copied_from_id IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard checklist lineage'; END IF; END $$;
      DROP TRIGGER requirement_origin_guard ON engineering_records;DROP FUNCTION guard_requirement_origin();
      ALTER TABLE engineering_records DROP CONSTRAINT ck_bom_origin;
      ALTER TABLE engineering_records ADD CONSTRAINT ck_bom_origin CHECK((copied_from_id IS NULL AND copy_reference IS NULL) OR (kind='bom' AND copied_from_id IS NOT NULL AND copy_reference IS NOT NULL));
      """);
}
