using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220003100_ValidationTestCases")]
public sealed class ValidationTestCases:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE engineering_records DROP CONSTRAINT engineering_records_kind_check;
      ALTER TABLE engineering_records ADD CONSTRAINT engineering_records_kind_check
        CHECK(kind IN ('project','component','bom','checklist','robot-model','firmware','validation','handover','test-case'));
      ALTER TABLE engineering_records ADD COLUMN test_case_id uuid, ADD COLUMN test_case_version uuid, ADD COLUMN rollback_reference varchar(120),
        ADD CONSTRAINT fk_validation_case FOREIGN KEY(organization_id,workspace_id,test_case_id)
          REFERENCES engineering_records(organization_id,workspace_id,id),
        ADD CONSTRAINT ck_validation_case CHECK(
          (test_case_id IS NULL AND test_case_version IS NULL AND rollback_reference IS NULL) OR
          (kind='validation' AND test_case_id IS NOT NULL AND test_case_version IS NOT NULL AND rollback_reference IS NOT NULL)),
        ADD CONSTRAINT ck_test_case_category CHECK(kind<>'test-case' OR (category IS NOT NULL AND category IN ('sil','hil','bench','site','inspection')));
      CREATE INDEX ix_validation_case ON engineering_records(organization_id,workspace_id,test_case_id);
      CREATE FUNCTION guard_validation_case() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF TG_OP='DELETE' THEN
          IF OLD.test_case_id IS NOT NULL THEN RAISE EXCEPTION 'Linked validation evidence is immutable' USING ERRCODE='check_violation'; END IF;
          RETURN OLD;
        END IF;
        IF NEW.test_case_id IS NOT NULL THEN
          IF TG_OP='INSERT' THEN RAISE EXCEPTION 'Link an existing draft validation result' USING ERRCODE='check_violation'; END IF;
          IF OLD.test_case_id IS NULL THEN
            IF OLD.lifecycle<>'draft' OR NEW.lifecycle<>'draft' OR NOT EXISTS(
              SELECT 1 FROM engineering_records c WHERE
                (c.organization_id,c.workspace_id,c.id,c.version,c.project_id,c.profile_id,c.profile_revision,c.category)=
                (NEW.organization_id,NEW.workspace_id,NEW.test_case_id,NEW.test_case_version,NEW.project_id,NEW.profile_id,NEW.profile_revision,NEW.category)
                AND c.kind='test-case' AND c.lifecycle='reviewed')
              THEN RAISE EXCEPTION 'Reviewed compatible test case required' USING ERRCODE='check_violation'; END IF;
          END IF;
        END IF;
        IF TG_OP='UPDATE' THEN
          IF OLD.test_case_id IS NOT NULL AND
            ROW(OLD.test_case_id,OLD.test_case_version,OLD.rollback_reference,OLD.code,OLD.name,OLD.reference,OLD.detail,OLD.project_id,OLD.profile_id,OLD.profile_revision,OLD.category,OLD.outcome,OLD.digest,OLD.occurred_at,OLD.evidence_source)
            IS DISTINCT FROM
            ROW(NEW.test_case_id,NEW.test_case_version,NEW.rollback_reference,NEW.code,NEW.name,NEW.reference,NEW.detail,NEW.project_id,NEW.profile_id,NEW.profile_revision,NEW.category,NEW.outcome,NEW.digest,NEW.occurred_at,NEW.evidence_source)
            THEN RAISE EXCEPTION 'Linked validation evidence is immutable' USING ERRCODE='check_violation'; END IF;
          IF OLD.lifecycle='draft' AND NEW.lifecycle='reviewed' AND (NEW.kind='test-case' OR NEW.test_case_id IS NOT NULL) THEN
            IF NEW.reviewed_by IS NULL OR NEW.reviewed_by=OLD.created_by OR NEW.reviewed_by=OLD.updated_by
              THEN RAISE EXCEPTION 'Independent reviewer required' USING ERRCODE='check_violation'; END IF;
            IF NEW.test_case_id IS NOT NULL AND (
                NOT EXISTS(SELECT 1 FROM engineering_records c WHERE c.id=NEW.test_case_id AND c.version=NEW.test_case_version AND c.lifecycle='reviewed')
                OR (NEW.evidence_source<>'not-executed' AND NOT EXISTS(SELECT 1 FROM stored_evidence_artifacts a
                  WHERE a.record_id=NEW.id AND a.digest=NEW.digest AND encode(sha256(a.payload),'hex')=NEW.digest)))
              THEN RAISE EXCEPTION 'Current case and verified evidence bytes required' USING ERRCODE='check_violation'; END IF;
          END IF;
        END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER validation_case_guard BEFORE INSERT OR UPDATE OR DELETE ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_validation_case();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE kind='test-case' OR test_case_id IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard test case evidence'; END IF; END $$;
      DROP TRIGGER validation_case_guard ON engineering_records; DROP FUNCTION guard_validation_case();
      DROP INDEX ix_validation_case;
      ALTER TABLE engineering_records DROP CONSTRAINT fk_validation_case,DROP CONSTRAINT ck_validation_case,DROP CONSTRAINT ck_test_case_category,
        DROP COLUMN test_case_id,DROP COLUMN test_case_version,DROP COLUMN rollback_reference,DROP CONSTRAINT engineering_records_kind_check;
      ALTER TABLE engineering_records ADD CONSTRAINT engineering_records_kind_check CHECK(kind IN ('project','component','bom','checklist','robot-model','firmware','validation','handover'));
      """);
}
