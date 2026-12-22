using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000900_VisionReleaseRegistry")]
public sealed class VisionReleaseRegistry : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE vision_releases (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
            project_id uuid NOT NULL, profile_revision uuid NOT NULL,
            revision int NOT NULL CHECK(revision>0),
            release_reference varchar(120) NOT NULL, model_id varchar(120) NOT NULL,
            model_version varchar(120) NOT NULL, camera_id varchar(120) NOT NULL,
            valid_until timestamptz NOT NULL, manifest text NOT NULL CHECK(octet_length(manifest) BETWEEN 1 AND 8192),
            manifest_sha256 varchar(64) NOT NULL CHECK(manifest_sha256 ~ '^[a-f0-9]{64}$'),
            status varchar(12) NOT NULL CHECK(status IN ('draft','submitted','approved','active','superseded','revoked')),
            approved_by uuid, approved_at timestamptz, approval_reference varchar(120),
            decision_reference varchar(120) NOT NULL,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
            FOREIGN KEY(organization_id,workspace_id,project_id) REFERENCES engineering_records(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,approved_by) REFERENCES actors(organization_id,workspace_id,id),
            UNIQUE(organization_id,workspace_id,project_id,camera_id,revision),
            UNIQUE(organization_id,workspace_id,release_reference),
            CHECK((approved_by IS NULL AND approved_at IS NULL AND approval_reference IS NULL AND status IN ('draft','submitted','revoked'))
                OR (approved_by IS NOT NULL AND approved_by<>created_by AND approved_at IS NOT NULL AND approval_reference IS NOT NULL
                    AND status IN ('approved','active','superseded','revoked')))
        );
        CREATE UNIQUE INDEX ux_vision_release_active ON vision_releases(organization_id,workspace_id,project_id,camera_id)
            WHERE status='active';
        CREATE INDEX ix_vision_release_scope ON vision_releases(organization_id,workspace_id,status,created_at,id);
        CREATE FUNCTION vision_release_guard() RETURNS trigger LANGUAGE plpgsql SET search_path=pg_catalog AS $$
        BEGIN
            IF TG_OP='DELETE' OR OLD.status='revoked'
                OR ROW(NEW.id,NEW.organization_id,NEW.workspace_id,NEW.project_id,NEW.profile_revision,NEW.revision,
                    NEW.release_reference,NEW.camera_id,NEW.created_by,NEW.created_at)
                    IS DISTINCT FROM ROW(OLD.id,OLD.organization_id,OLD.workspace_id,OLD.project_id,OLD.profile_revision,OLD.revision,
                    OLD.release_reference,OLD.camera_id,OLD.created_by,OLD.created_at)
                OR (OLD.status<>'draft' AND ROW(NEW.model_id,NEW.model_version,NEW.valid_until,NEW.manifest,NEW.manifest_sha256)
                    IS DISTINCT FROM ROW(OLD.model_id,OLD.model_version,OLD.valid_until,OLD.manifest,OLD.manifest_sha256))
                OR (OLD.approved_by IS NOT NULL AND ROW(NEW.approved_by,NEW.approved_at,NEW.approval_reference)
                    IS DISTINCT FROM ROW(OLD.approved_by,OLD.approved_at,OLD.approval_reference))
                OR NEW.version=OLD.version OR NOT (
                    (OLD.status='draft' AND NEW.status IN ('draft','submitted','revoked')) OR
                    (OLD.status='submitted' AND NEW.status IN ('approved','revoked')) OR
                    (OLD.status='approved' AND NEW.status IN ('active','revoked')) OR
                    (OLD.status='active' AND NEW.status IN ('superseded','revoked')) OR
                    (OLD.status='superseded' AND NEW.status IN ('active','revoked')))
                THEN RAISE EXCEPTION 'Vision release history is immutable' USING ERRCODE='check_violation';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER vision_release_guard BEFORE UPDATE OR DELETE ON vision_releases
            FOR EACH ROW EXECUTE FUNCTION vision_release_guard();
        CREATE TRIGGER vision_release_truncate BEFORE TRUNCATE ON vision_releases
            FOR EACH STATEMENT EXECUTE FUNCTION public.reject_history_rewrite();
        """);

    protected override void Down(MigrationBuilder migration) => migration.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM vision_releases) THEN
            RAISE EXCEPTION 'Downgrade would discard vision release history'; END IF; END $$;
        DROP TABLE vision_releases;
        DROP FUNCTION vision_release_guard();
        """);
}
