using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001200_EngineeringRegister")]
public sealed class EngineeringRegister:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE engineering_records(
        id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
        kind varchar(20) NOT NULL CHECK(kind IN ('project','component','bom','checklist','robot-model','firmware','validation','handover')),
        project_id uuid, profile_id uuid NOT NULL, profile_revision uuid NOT NULL,
        code varchar(64) NOT NULL, name varchar(200) NOT NULL, reference varchar(200) NOT NULL, detail varchar(500) NOT NULL,
        category varchar(40), quantity numeric(18,4), unit varchar(32), outcome varchar(20), digest varchar(64), occurred_at timestamptz,
        lifecycle varchar(12) NOT NULL CHECK(lifecycle IN ('draft','reviewed','retired')),
        review_reference varchar(120), reviewed_by uuid, reviewed_at timestamptz,
        created_by uuid NOT NULL, created_at timestamptz NOT NULL, updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
        UNIQUE(organization_id,workspace_id,id),
        UNIQUE(organization_id,workspace_id,kind,code),
        FOREIGN KEY(organization_id,workspace_id,profile_id) REFERENCES equipment_profiles(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,project_id) REFERENCES engineering_records(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id),
        FOREIGN KEY(organization_id,workspace_id,reviewed_by) REFERENCES actors(organization_id,workspace_id,id),
        CHECK((kind='project')=(project_id IS NULL)),
        CHECK(updated_at>=created_at),
        CHECK((kind='bom' AND quantity IS NOT NULL AND unit IS NOT NULL) OR (kind<>'bom' AND quantity IS NULL AND unit IS NULL)),
        CHECK((kind IN ('checklist','validation') AND outcome IN ('pass','fail','blocked') AND outcome IS NOT NULL AND occurred_at IS NOT NULL)
            OR (kind NOT IN ('checklist','validation') AND outcome IS NULL AND occurred_at IS NULL)),
        CHECK((kind IN ('robot-model','firmware','validation'))=(digest IS NOT NULL)),
        CHECK((review_reference IS NULL AND reviewed_by IS NULL AND reviewed_at IS NULL AND lifecycle<>'reviewed') OR
           (review_reference IS NOT NULL AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL AND lifecycle<>'draft')),
        CHECK(quantity IS NULL OR quantity>0),
        CHECK(digest IS NULL OR digest ~ '^[0-9a-f]{64}$')
      );
      CREATE INDEX ix_engineering_scope ON engineering_records(organization_id,workspace_id,kind,lifecycle,id);
      CREATE INDEX ix_engineering_project ON engineering_records(organization_id,workspace_id,project_id);
      CREATE FUNCTION guard_engineering_review() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF OLD.lifecycle='retired' OR (OLD.lifecycle='reviewed' AND
          (TG_OP='DELETE' OR NEW.lifecycle<>'retired' OR
           ROW(OLD.id,OLD.organization_id,OLD.workspace_id,OLD.kind,OLD.project_id,OLD.profile_id,OLD.profile_revision,OLD.code,OLD.name,
             OLD.reference,OLD.detail,OLD.category,OLD.quantity,OLD.unit,OLD.outcome,OLD.digest,OLD.occurred_at,OLD.review_reference,OLD.reviewed_by,OLD.reviewed_at,OLD.created_by,OLD.created_at)
           IS DISTINCT FROM ROW(NEW.id,NEW.organization_id,NEW.workspace_id,NEW.kind,NEW.project_id,NEW.profile_id,NEW.profile_revision,NEW.code,NEW.name,
             NEW.reference,NEW.detail,NEW.category,NEW.quantity,NEW.unit,NEW.outcome,NEW.digest,NEW.occurred_at,NEW.review_reference,NEW.reviewed_by,NEW.reviewed_at,NEW.created_by,NEW.created_at))) THEN
           RAISE EXCEPTION 'Reviewed engineering evidence is immutable' USING ERRCODE='check_violation';
        END IF;
        IF TG_OP='DELETE' THEN RETURN OLD; END IF; RETURN NEW;
      END $$;
      CREATE TRIGGER engineering_review_guard BEFORE UPDATE OR DELETE ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_engineering_review();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records) THEN RAISE EXCEPTION 'Downgrade would discard engineering evidence'; END IF; END $$;
      DROP TABLE engineering_records; DROP FUNCTION guard_engineering_review();
      """);
}
