using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220003200_EvidenceStorageCapacity")]
public sealed class EvidenceStorageCapacity:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      ALTER TABLE stored_evidence_artifacts DROP CONSTRAINT stored_evidence_artifacts_payload_check;
      ALTER TABLE stored_evidence_artifacts ADD CONSTRAINT stored_evidence_artifacts_payload_check CHECK(octet_length(payload) BETWEEN 1 AND 1048576);
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM stored_evidence_artifacts WHERE octet_length(payload)>16384) THEN RAISE EXCEPTION 'Downgrade would exclude retained evidence'; END IF; END $$;
      ALTER TABLE stored_evidence_artifacts DROP CONSTRAINT stored_evidence_artifacts_payload_check;
      ALTER TABLE stored_evidence_artifacts ADD CONSTRAINT stored_evidence_artifacts_payload_check CHECK(octet_length(payload) BETWEEN 1 AND 16384);
      """);
}
