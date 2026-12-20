using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002700_ExternalInspectionProvenance")]
public sealed class ExternalInspectionProvenance:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE engineering_records DROP CONSTRAINT ck_evidence_source;
      ALTER TABLE engineering_records ADD CONSTRAINT ck_evidence_source CHECK(
        evidence_source IS NULL OR (kind='validation' AND (
          (evidence_source='not-executed' AND outcome='blocked') OR
          (category='sil' AND evidence_source IN ('fixture','external-simulation')) OR
          (category='inspection' AND evidence_source='external-perception') OR
          (category IN ('hil','bench','site') AND evidence_source='measured'))));
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM engineering_records WHERE category='inspection' AND kind='validation') THEN RAISE EXCEPTION 'Downgrade would discard inspection provenance'; END IF; END $$;
      ALTER TABLE engineering_records DROP CONSTRAINT ck_evidence_source;
      ALTER TABLE engineering_records ADD CONSTRAINT ck_evidence_source CHECK(
        evidence_source IS NULL OR (kind='validation' AND (
          (evidence_source='not-executed' AND outcome='blocked') OR
          (category='sil' AND evidence_source IN ('fixture','external-simulation')) OR
          (category IN ('hil','bench','site') AND evidence_source='measured'))));
      """);
}
