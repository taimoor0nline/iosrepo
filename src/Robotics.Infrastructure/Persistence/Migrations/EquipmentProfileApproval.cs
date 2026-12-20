using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001000_EquipmentProfileApproval")]
public sealed class EquipmentProfileApproval : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE equipment_profiles ADD COLUMN manufacturer varchar(120), ADD COLUMN model varchar(120),
            ADD COLUMN document_reference varchar(200), ADD COLUMN lifecycle varchar(12) NOT NULL DEFAULT 'draft',
            ADD COLUMN approval_reference varchar(120), ADD COLUMN approved_revision uuid,
            ADD COLUMN approved_by uuid, ADD COLUMN approved_at timestamptz,
            ADD CONSTRAINT ck_profiles_lifecycle CHECK(lifecycle IN ('draft','approved','retired')),
            ADD CONSTRAINT ck_profiles_approval CHECK(
                (approved_revision IS NULL AND approval_reference IS NULL AND approved_by IS NULL AND approved_at IS NULL AND lifecycle<>'approved') OR
                (approved_revision IS NOT NULL AND approval_reference IS NOT NULL AND approved_by IS NOT NULL AND approved_at IS NOT NULL
                    AND lifecycle<>'draft' AND manufacturer IS NOT NULL AND model IS NOT NULL AND document_reference IS NOT NULL)),
            ADD CONSTRAINT fk_profiles_approver FOREIGN KEY(organization_id,workspace_id,approved_by)
                REFERENCES actors(organization_id,workspace_id,id) ON DELETE RESTRICT;
        CREATE INDEX ix_profiles_scope_lifecycle ON equipment_profiles(organization_id,workspace_id,lifecycle,id);
        CREATE FUNCTION guard_equipment_profile_revision() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
            IF OLD.lifecycle='retired' OR (OLD.lifecycle='approved' AND
                (TG_OP='DELETE' OR NEW.lifecycle <> 'retired' OR ROW(OLD.id,OLD.organization_id,OLD.workspace_id,OLD.asset_id,OLD.revision,
                    OLD.name,OLD.manufacturer,OLD.model,OLD.document_reference,OLD.approval_reference,OLD.approved_revision,OLD.approved_by,OLD.approved_at,OLD.created_by,OLD.created_at)
                  IS DISTINCT FROM ROW(NEW.id,NEW.organization_id,NEW.workspace_id,NEW.asset_id,NEW.revision,
                    NEW.name,NEW.manufacturer,NEW.model,NEW.document_reference,NEW.approval_reference,NEW.approved_revision,NEW.approved_by,NEW.approved_at,NEW.created_by,NEW.created_at))) THEN
                RAISE EXCEPTION 'Approved/retired equipment profile is immutable' USING ERRCODE='check_violation';
            END IF;
            IF TG_OP='DELETE' THEN RETURN OLD; END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER equipment_profile_revision_guard BEFORE UPDATE OR DELETE ON equipment_profiles
            FOR EACH ROW EXECUTE FUNCTION guard_equipment_profile_revision();
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM equipment_profiles WHERE lifecycle<>'draft' OR manufacturer IS NOT NULL OR model IS NOT NULL OR document_reference IS NOT NULL)
            THEN RAISE EXCEPTION 'Downgrade would discard equipment profile approval evidence'; END IF;
        END $$;
        DROP TRIGGER equipment_profile_revision_guard ON equipment_profiles;
        DROP FUNCTION guard_equipment_profile_revision();
        DROP INDEX ix_profiles_scope_lifecycle;
        ALTER TABLE equipment_profiles DROP CONSTRAINT ck_profiles_approval,DROP CONSTRAINT ck_profiles_lifecycle,DROP CONSTRAINT fk_profiles_approver,
            DROP COLUMN manufacturer,DROP COLUMN model,DROP COLUMN document_reference,DROP COLUMN lifecycle,
            DROP COLUMN approval_reference,DROP COLUMN approved_revision,DROP COLUMN approved_by,DROP COLUMN approved_at;
        """);
}
