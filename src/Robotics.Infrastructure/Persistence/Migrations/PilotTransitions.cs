using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261221003600_PilotTransitions")]
public sealed class PilotTransitions : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE pilot_transitions(
            sequence bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL, project_id uuid NOT NULL,
            project_version uuid NOT NULL, profile_revision uuid NOT NULL,
            version uuid NOT NULL UNIQUE, previous_version uuid,
            action varchar(16) NOT NULL CHECK(action IN ('register','deploy','support','resolve','submit','return','approve','reopen')),
            state varchar(16) NOT NULL CHECK(state IN ('onboarding','deployed','support','submitted','returned','documented')),
            reference varchar(120) NOT NULL, customer_reference varchar(120) NOT NULL, support_reference varchar(120) NOT NULL,
            evidence_snapshot varchar(64) NOT NULL, actor_id uuid NOT NULL, occurred_at timestamptz NOT NULL,
            CHECK((action='register')=(previous_version IS NULL)),
            UNIQUE(organization_id,workspace_id,project_id,version),
            FOREIGN KEY(organization_id,workspace_id,project_id,previous_version)
                REFERENCES pilot_transitions(organization_id,workspace_id,project_id,version),
            FOREIGN KEY(organization_id,workspace_id,project_id) REFERENCES engineering_records(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,actor_id) REFERENCES actors(organization_id,workspace_id,id)
        );
        CREATE UNIQUE INDEX ux_pilot_registration ON pilot_transitions(organization_id,workspace_id,project_id) WHERE previous_version IS NULL;
        CREATE UNIQUE INDEX ux_pilot_successor ON pilot_transitions(previous_version) WHERE previous_version IS NOT NULL;
        CREATE INDEX ix_pilot_timeline ON pilot_transitions(organization_id,workspace_id,project_id,sequence DESC);
        CREATE FUNCTION preserve_pilot_history() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'Pilot history is append-only' USING ERRCODE='check_violation';
        END $$;
        CREATE TRIGGER pilot_history_guard BEFORE UPDATE OR DELETE ON pilot_transitions
            FOR EACH ROW EXECUTE FUNCTION preserve_pilot_history();
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM pilot_transitions) THEN
            RAISE EXCEPTION 'Downgrade would discard pilot history';
        END IF; END $$;
        DROP TABLE pilot_transitions;
        DROP FUNCTION preserve_pilot_history();
        """);
}
