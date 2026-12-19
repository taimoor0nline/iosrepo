using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000100_RegistryBaseline")]
public sealed class RegistryBaseline : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE workspace_scopes (
                organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
                CONSTRAINT pk_workspace_scopes PRIMARY KEY (organization_id, workspace_id)
            );
            CREATE TABLE actors (
                organization_id uuid NOT NULL, workspace_id uuid NOT NULL, id uuid NOT NULL,
                kind integer NOT NULL, display_name varchar(200) NOT NULL,
                CONSTRAINT pk_actors PRIMARY KEY (organization_id, workspace_id, id),
                CONSTRAINT fk_actors_workspace FOREIGN KEY (organization_id, workspace_id)
                    REFERENCES workspace_scopes ON DELETE RESTRICT,
                CONSTRAINT ck_actors_kind CHECK (kind IN (0, 1))
            );
            """);

        CreateAudited(migrationBuilder, "sites", """
            code varchar(64) NOT NULL, name varchar(200) NOT NULL,
            """);
        CreateAudited(migrationBuilder, "assets", """
            site_id uuid NOT NULL, code varchar(64) NOT NULL, name varchar(200) NOT NULL,
            status integer NOT NULL,
            CONSTRAINT ck_assets_status CHECK (status IN (0, 1, 2)),
            CONSTRAINT fk_assets_site FOREIGN KEY (organization_id, workspace_id, site_id)
                REFERENCES sites (organization_id, workspace_id, id) ON DELETE RESTRICT,
            """);
        CreateAudited(migrationBuilder, "equipment_profiles", """
            asset_id uuid NOT NULL, revision integer NOT NULL, name varchar(200) NOT NULL,
            CONSTRAINT ck_profiles_revision CHECK (revision > 0),
            CONSTRAINT fk_equipment_profiles_asset FOREIGN KEY (organization_id, workspace_id, asset_id)
                REFERENCES assets (organization_id, workspace_id, id) ON DELETE RESTRICT,
            """);
        CreateAudited(migrationBuilder, "edges", """
            site_id uuid NOT NULL, code varchar(64) NOT NULL, name varchar(200) NOT NULL,
            CONSTRAINT fk_edges_site FOREIGN KEY (organization_id, workspace_id, site_id)
                REFERENCES sites (organization_id, workspace_id, id) ON DELETE RESTRICT,
            """);

        foreach (var table in new[] { "sites", "assets", "edges" })
            migrationBuilder.Sql($"CREATE UNIQUE INDEX ux_{table}_code ON {table} (organization_id, workspace_id, code);");
        migrationBuilder.Sql("""
            CREATE UNIQUE INDEX ux_equipment_profiles_revision ON equipment_profiles
                (organization_id, workspace_id, asset_id, revision);
            CREATE TABLE registry_audit_events (
                id uuid NOT NULL, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
                actor_id uuid NOT NULL, target_id uuid NOT NULL, target_type varchar(80) NOT NULL,
                action varchar(16) NOT NULL, occurred_at timestamptz NOT NULL, correlation_id uuid NOT NULL,
                CONSTRAINT pk_registry_audit_events PRIMARY KEY (id),
                CONSTRAINT fk_registry_audit_actor FOREIGN KEY (organization_id, workspace_id, actor_id)
                    REFERENCES actors (organization_id, workspace_id, id) ON DELETE RESTRICT
            );
            """);
    }

    private static void CreateAudited(MigrationBuilder migrations, string table, string fields) =>
        migrations.Sql($"""
            CREATE TABLE {table} (
                id uuid NOT NULL, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
                created_by uuid NOT NULL, updated_by uuid NOT NULL,
                created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
                {fields}
                CONSTRAINT pk_{table} PRIMARY KEY (id),
                CONSTRAINT ak_{table}_scope UNIQUE (organization_id, workspace_id, id),
                CONSTRAINT ck_{table}_audit_time CHECK (updated_at >= created_at),
                CONSTRAINT fk_{table}_workspace FOREIGN KEY (organization_id, workspace_id)
                    REFERENCES workspace_scopes ON DELETE RESTRICT,
                CONSTRAINT fk_{table}_creator FOREIGN KEY (organization_id, workspace_id, created_by)
                    REFERENCES actors (organization_id, workspace_id, id) ON DELETE RESTRICT,
                CONSTRAINT fk_{table}_updater FOREIGN KEY (organization_id, workspace_id, updated_by)
                    REFERENCES actors (organization_id, workspace_id, id) ON DELETE RESTRICT
            );
            """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE registry_audit_events;
        DROP TABLE edges;
        DROP TABLE equipment_profiles;
        DROP TABLE assets;
        DROP TABLE sites;
        DROP TABLE actors;
        DROP TABLE workspace_scopes;
        """);
}
