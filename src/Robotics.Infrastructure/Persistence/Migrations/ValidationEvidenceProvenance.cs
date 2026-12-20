using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001700_ValidationEvidenceProvenance")]
public sealed class ValidationEvidenceProvenance:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE engineering_records ADD COLUMN evidence_source varchar(24);
      ALTER TABLE engineering_records ADD CONSTRAINT ck_evidence_source CHECK(
        evidence_source IS NULL OR (kind='validation' AND (
          (evidence_source='not-executed' AND outcome='blocked') OR
          (category='sil' AND evidence_source IN ('fixture','external-simulation')) OR
          (category IN ('hil','bench','site') AND evidence_source='measured'))));
      CREATE FUNCTION guard_validation_source() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF NEW.kind='validation' AND NEW.evidence_source IS NULL THEN
          IF TG_OP='INSERT' THEN RAISE EXCEPTION 'Validation source required' USING ERRCODE='check_violation'; END IF;
          IF OLD.lifecycle='draft' AND NEW.lifecycle='reviewed' THEN RAISE EXCEPTION 'Legacy source must be classified before review' USING ERRCODE='check_violation'; END IF;
        END IF;
        IF TG_OP='UPDATE' AND OLD.lifecycle<>'draft' AND NEW.evidence_source IS DISTINCT FROM OLD.evidence_source
          THEN RAISE EXCEPTION 'Reviewed evidence provenance is immutable' USING ERRCODE='check_violation'; END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER validation_source_guard BEFORE INSERT OR UPDATE ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_validation_source();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE evidence_source IS NOT NULL) THEN RAISE EXCEPTION 'Downgrade would discard validation provenance'; END IF; END $$;
      DROP TRIGGER validation_source_guard ON engineering_records;DROP FUNCTION guard_validation_source();
      ALTER TABLE engineering_records DROP CONSTRAINT ck_evidence_source,DROP COLUMN evidence_source;
      """);
}
