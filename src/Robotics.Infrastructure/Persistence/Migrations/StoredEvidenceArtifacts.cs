using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002100_StoredEvidenceArtifacts")]
public sealed class StoredEvidenceArtifacts:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE stored_evidence_artifacts(
        record_id uuid PRIMARY KEY,organization_id uuid NOT NULL,workspace_id uuid NOT NULL,
        filename varchar(100) NOT NULL,digest varchar(64) NOT NULL CHECK(digest ~ '^[0-9a-f]{64}$'),
        payload bytea NOT NULL CHECK(octet_length(payload) BETWEEN 1 AND 16384),
        attached_by uuid NOT NULL,attached_at timestamptz NOT NULL,
        FOREIGN KEY(organization_id,workspace_id,record_id) REFERENCES engineering_records(organization_id,workspace_id,id) ON DELETE RESTRICT,
        FOREIGN KEY(organization_id,workspace_id,attached_by) REFERENCES actors(organization_id,workspace_id,id)
      );
      CREATE INDEX ix_stored_evidence_scope ON stored_evidence_artifacts(organization_id,workspace_id);
      CREATE FUNCTION guard_stored_evidence() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        RAISE EXCEPTION 'Stored evidence bytes are immutable' USING ERRCODE='check_violation';
      END $$;
      CREATE TRIGGER stored_evidence_guard BEFORE UPDATE OR DELETE ON stored_evidence_artifacts FOR EACH ROW EXECUTE FUNCTION guard_stored_evidence();
      CREATE FUNCTION guard_stored_evidence_digest() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF NEW.digest IS DISTINCT FROM OLD.digest AND EXISTS(SELECT 1 FROM stored_evidence_artifacts WHERE record_id=OLD.id) THEN
          RAISE EXCEPTION 'Create a new record to change attached evidence' USING ERRCODE='check_violation';
        END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER stored_evidence_digest_guard BEFORE UPDATE ON engineering_records FOR EACH ROW EXECUTE FUNCTION guard_stored_evidence_digest();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM stored_evidence_artifacts) THEN RAISE EXCEPTION 'Downgrade would discard stored evidence'; END IF; END $$;
      DROP TRIGGER stored_evidence_digest_guard ON engineering_records;DROP FUNCTION guard_stored_evidence_digest();
      DROP TABLE stored_evidence_artifacts;DROP FUNCTION guard_stored_evidence();
      """);
}
