using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001500_RobotModelImport")]
public sealed class RobotModelImport:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE robot_model_structures(
        record_id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
        digest varchar(64) NOT NULL CHECK(digest ~ '^[0-9a-f]{64}$'), structure jsonb NOT NULL,
        FOREIGN KEY(organization_id,workspace_id,record_id) REFERENCES engineering_records(organization_id,workspace_id,id)
      );
      CREATE FUNCTION guard_robot_structure() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF NOT EXISTS(SELECT 1 FROM engineering_records WHERE id=COALESCE(NEW.record_id,OLD.record_id) AND kind='robot-model' AND lifecycle='draft')
          THEN RAISE EXCEPTION 'Robot structure requires a draft model' USING ERRCODE='check_violation'; END IF;
        IF TG_OP='DELETE' THEN RETURN OLD; END IF; RETURN NEW;
      END $$;
      CREATE TRIGGER robot_structure_guard BEFORE INSERT OR UPDATE OR DELETE ON robot_model_structures FOR EACH ROW EXECUTE FUNCTION guard_robot_structure();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM robot_model_structures) THEN RAISE EXCEPTION 'Downgrade would discard robot engineering structures'; END IF; END $$;
      DROP TABLE robot_model_structures;DROP FUNCTION guard_robot_structure();
      """);
}
