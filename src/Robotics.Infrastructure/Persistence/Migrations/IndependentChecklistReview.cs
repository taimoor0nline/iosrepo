using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002800_IndependentChecklistReview")]
public sealed class IndependentChecklistReview:Migration
{
    // Keep the historical migration literal rather than referencing current application constants.
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE FUNCTION guard_independent_checklist_review() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF NEW.kind='checklist' AND NEW.category IN ('owner-authorization','oem-interface-review','hazard-assessment','isolation-plan','protective-function-review','operator-qualification','site-security-review') AND NEW.lifecycle='reviewed' THEN
          IF TG_OP='INSERT' THEN RAISE EXCEPTION 'Checklist must start as draft' USING ERRCODE='check_violation'; END IF;
          IF OLD.lifecycle='draft' AND (NEW.reviewed_by IS NULL OR NEW.reviewed_by=OLD.created_by OR NEW.reviewed_by=OLD.updated_by OR NEW.category IS DISTINCT FROM OLD.category)
            THEN RAISE EXCEPTION 'Independent documentation reviewer required' USING ERRCODE='check_violation'; END IF;
        END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER independent_checklist_review_guard BEFORE INSERT OR UPDATE ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_independent_checklist_review();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE kind='checklist' AND category IN ('owner-authorization','oem-interface-review','hazard-assessment','isolation-plan','protective-function-review','operator-qualification','site-security-review')) THEN RAISE EXCEPTION 'Downgrade would remove independent checklist review protection'; END IF; END $$;
      DROP TRIGGER independent_checklist_review_guard ON engineering_records; DROP FUNCTION guard_independent_checklist_review();
      """);
}
