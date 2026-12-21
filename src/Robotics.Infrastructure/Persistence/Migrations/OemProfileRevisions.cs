using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261221003700_OemProfileRevisions")]
public sealed class OemProfileRevisions : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE oem_profile_revisions (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
            profile_id uuid NOT NULL, profile_revision uuid NOT NULL, revision int NOT NULL CHECK(revision>0),
            version uuid NOT NULL, change_no bigint NOT NULL CHECK(change_no>0),
            state varchar(12) NOT NULL CHECK(state IN ('draft','approved','superseded','retired')),
            reference varchar(120) NOT NULL, document jsonb NOT NULL CHECK(jsonb_typeof(document)='object'),
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid NOT NULL, updated_at timestamptz NOT NULL,
            approved_by uuid, approved_at timestamptz, approval_reference varchar(120), closure_reference varchar(120),
            UNIQUE(organization_id,workspace_id,profile_id,revision),
            FOREIGN KEY(organization_id,workspace_id,profile_id) REFERENCES equipment_profiles(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,approved_by) REFERENCES actors(organization_id,workspace_id,id),
            CHECK((approved_by IS NULL AND approved_at IS NULL AND approval_reference IS NULL AND state<>'approved')
                OR (approved_by IS NOT NULL AND approved_by<>created_by AND approved_at IS NOT NULL
                    AND approval_reference IS NOT NULL AND state<>'draft')),
            CHECK((state IN ('retired','superseded'))=(closure_reference IS NOT NULL))
        );
        CREATE UNIQUE INDEX ux_oem_open_state ON oem_profile_revisions(organization_id,workspace_id,profile_id,state)
            WHERE state IN ('draft','approved');
        CREATE FUNCTION oem_immutable_content() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP='DELETE' OR OLD.state IN ('retired','superseded') OR
                ROW(NEW.organization_id,NEW.workspace_id,NEW.profile_id,NEW.profile_revision,NEW.id,NEW.revision,
                    NEW.reference,NEW.document,NEW.created_by,NEW.created_at) IS DISTINCT FROM
                ROW(OLD.organization_id,OLD.workspace_id,OLD.profile_id,OLD.profile_revision,OLD.id,OLD.revision,
                    OLD.reference,OLD.document,OLD.created_by,OLD.created_at)
                OR NEW.change_no<=OLD.change_no OR NEW.version=OLD.version
                OR NEW.state='draft' OR (OLD.state='approved' AND (NEW.state='approved' OR
                    ROW(NEW.approved_by,NEW.approved_at,NEW.approval_reference) IS DISTINCT FROM
                    ROW(OLD.approved_by,OLD.approved_at,OLD.approval_reference))) THEN
                RAISE EXCEPTION 'OEM configuration content and decisions are immutable' USING ERRCODE='check_violation';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER oem_content_guard BEFORE UPDATE OR DELETE ON oem_profile_revisions
            FOR EACH ROW EXECUTE FUNCTION oem_immutable_content();
        """);

    protected override void Down(MigrationBuilder migration) => migration.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM oem_profile_revisions) THEN
            RAISE EXCEPTION 'Downgrade would discard OEM history';
        END IF; END $$;
        DROP TABLE oem_profile_revisions;
        DROP FUNCTION oem_immutable_content();
        """);
}
