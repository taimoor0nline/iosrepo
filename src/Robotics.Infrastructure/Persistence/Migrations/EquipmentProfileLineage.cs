using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002600_EquipmentProfileLineage")]
public sealed class EquipmentProfileLineage:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE equipment_profiles ADD COLUMN copied_from_id uuid, ADD COLUMN compatibility_reference varchar(120),
        ADD CONSTRAINT fk_profile_source FOREIGN KEY(organization_id,workspace_id,copied_from_id)
          REFERENCES equipment_profiles(organization_id,workspace_id,id) ON DELETE RESTRICT,
        ADD CONSTRAINT ck_profile_source CHECK((copied_from_id IS NULL)=(compatibility_reference IS NULL) AND copied_from_id IS DISTINCT FROM id);
      CREATE FUNCTION guard_profile_lineage() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF ROW(NEW.copied_from_id,NEW.compatibility_reference) IS DISTINCT FROM ROW(OLD.copied_from_id,OLD.compatibility_reference)
          THEN RAISE EXCEPTION 'Template lineage is immutable' USING ERRCODE='check_violation'; END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER profile_lineage_guard BEFORE UPDATE ON equipment_profiles FOR EACH ROW EXECUTE FUNCTION guard_profile_lineage();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM equipment_profiles WHERE copied_from_id IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard template lineage'; END IF; END $$;
      DROP TRIGGER profile_lineage_guard ON equipment_profiles; DROP FUNCTION guard_profile_lineage();
      ALTER TABLE equipment_profiles DROP CONSTRAINT fk_profile_source,DROP CONSTRAINT ck_profile_source,DROP COLUMN copied_from_id,DROP COLUMN compatibility_reference;
      """);
}
