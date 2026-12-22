using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222001200_EdgeConfigurationReleases")]
public sealed class EdgeConfigurationReleases : Migration
{
    protected override void Up(MigrationBuilder migrations) => migrations.Sql("""
        CREATE TABLE edge_configuration_releases (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL, edge_id uuid NOT NULL,
            generation integer NOT NULL CHECK (generation>0),
            sequence integer NOT NULL CHECK (sequence>0),
            lease_hours integer NOT NULL CHECK (lease_hours IN (1,6,24)),
            approval_reference varchar(120) NOT NULL CHECK (approval_reference ~ '^[A-Za-z0-9_.:-]+$'),
            created_by uuid NOT NULL, created_at timestamptz NOT NULL, version uuid NOT NULL,
            UNIQUE (organization_id,workspace_id,edge_id,sequence),
            UNIQUE (organization_id,workspace_id,id),
            FOREIGN KEY (organization_id,workspace_id,edge_id)
                REFERENCES edges(organization_id,workspace_id,id) ON DELETE RESTRICT,
            FOREIGN KEY (organization_id,workspace_id,created_by)
                REFERENCES actors(organization_id,workspace_id,id) ON DELETE RESTRICT
        );
        CREATE INDEX ix_edge_configuration_releases_scope ON edge_configuration_releases(organization_id,workspace_id,created_at,id);
        CREATE TABLE edge_configuration_deliveries (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
            release_id uuid NOT NULL, ordinal integer NOT NULL CHECK (ordinal>0),
            payload text NOT NULL CHECK(length(payload) BETWEEN 1 AND 16384),
            signature varchar(128) NOT NULL CHECK(length(signature)=88 AND octet_length(decode(signature,'base64'))=64),
            payload_sha256 varchar(64) NOT NULL CHECK(payload_sha256 = encode(sha256(decode(payload,'base64')),'hex')),
            issued_at timestamptz NOT NULL, expires_at timestamptz NOT NULL,
            acknowledged_at timestamptz NULL CHECK(acknowledged_at>=issued_at AND acknowledged_at<expires_at),
            CHECK(expires_at>issued_at AND expires_at-issued_at<=interval '24 hours'),
            UNIQUE (organization_id,workspace_id,release_id,ordinal),
            FOREIGN KEY(organization_id,workspace_id,release_id)
                REFERENCES edge_configuration_releases(organization_id,workspace_id,id) ON DELETE RESTRICT
        );
        CREATE FUNCTION guard_edge_configuration_release() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'Edge configuration release is immutable' USING ERRCODE='check_violation';
        END $$;
        CREATE TRIGGER edge_configuration_release_guard BEFORE UPDATE OR DELETE ON edge_configuration_releases
            FOR EACH ROW EXECUTE FUNCTION guard_edge_configuration_release();
        CREATE TRIGGER edge_configuration_release_truncate_guard BEFORE TRUNCATE ON edge_configuration_releases
            FOR EACH STATEMENT EXECUTE FUNCTION guard_edge_configuration_release();
        CREATE TRIGGER edge_configuration_delivery_truncate_guard BEFORE TRUNCATE ON edge_configuration_deliveries
            FOR EACH STATEMENT EXECUTE FUNCTION guard_edge_configuration_release();
        CREATE FUNCTION guard_edge_configuration_delivery() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP='INSERT' THEN
                IF NEW.acknowledged_at IS NOT NULL THEN
                    RAISE EXCEPTION 'Edge configuration deliveries start unacknowledged' USING ERRCODE='check_violation';
                END IF;
                RETURN NEW;
            END IF;
            IF TG_OP='DELETE' THEN
                RAISE EXCEPTION 'Edge configuration delivery is immutable' USING ERRCODE='check_violation';
            END IF;
            IF OLD.acknowledged_at IS NOT NULL OR NEW.acknowledged_at IS NULL OR
                (to_jsonb(NEW)-'acknowledged_at') IS DISTINCT FROM (to_jsonb(OLD)-'acknowledged_at')
            THEN RAISE EXCEPTION 'Only first edge configuration acknowledgement may change delivery' USING ERRCODE='check_violation';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER edge_configuration_delivery_guard BEFORE INSERT OR UPDATE OR DELETE ON edge_configuration_deliveries
            FOR EACH ROW EXECUTE FUNCTION guard_edge_configuration_delivery();
        """);

    protected override void Down(MigrationBuilder migrations) => migrations.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM edge_configuration_releases) THEN
                RAISE EXCEPTION 'Downgrade would discard managed edge configuration release history';
            END IF;
        END $$;
        DROP TABLE edge_configuration_deliveries;
        DROP TABLE edge_configuration_releases;
        DROP FUNCTION guard_edge_configuration_delivery();
        DROP FUNCTION guard_edge_configuration_release();
        """);
}
