using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000600_WorkspaceAdministration")]
public sealed class WorkspaceAdministration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE organization_catalog (
                id uuid PRIMARY KEY, name varchar(200) NOT NULL,
                created_at timestamptz NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL
            );
            CREATE TABLE workspace_catalog (
                organization_id uuid NOT NULL, workspace_id uuid NOT NULL, name varchar(200) NOT NULL,
                created_by uuid, updated_by uuid, created_at timestamptz NOT NULL,
                updated_at timestamptz NOT NULL, version uuid NOT NULL,
                PRIMARY KEY (organization_id,workspace_id),
                FOREIGN KEY (organization_id) REFERENCES organization_catalog ON DELETE RESTRICT,
                FOREIGN KEY (organization_id,workspace_id) REFERENCES workspace_scopes ON DELETE RESTRICT,
                FOREIGN KEY (organization_id,workspace_id,created_by) REFERENCES actors ON DELETE RESTRICT,
                FOREIGN KEY (organization_id,workspace_id,updated_by) REFERENCES actors ON DELETE RESTRICT
            );
            INSERT INTO organization_catalog
                SELECT DISTINCT organization_id,'Organization '||left(organization_id::text,8),now(),now(),gen_random_uuid()
                FROM workspace_scopes;
            INSERT INTO workspace_catalog(organization_id,workspace_id,name,created_at,updated_at,version)
                SELECT organization_id,workspace_id,'Workspace '||left(workspace_id::text,8),now(),now(),gen_random_uuid()
                FROM workspace_scopes;
            """);
        foreach (var table in new[] { "teams", "customers", "service_partners" })
            Create(migrationBuilder, table, "code varchar(64) NOT NULL, name varchar(200) NOT NULL, UNIQUE (organization_id,workspace_id,code),");
        migrationBuilder.Sql("""
            ALTER TABLE sites ADD COLUMN customer_id uuid,
                ADD FOREIGN KEY (organization_id,workspace_id,customer_id) REFERENCES customers(organization_id,workspace_id,id) ON DELETE RESTRICT;
            """);
        Create(migrationBuilder, "asset_locations", """
            code varchar(64) NOT NULL, name varchar(200) NOT NULL, site_id uuid NOT NULL,
            UNIQUE (organization_id,workspace_id,code),
            UNIQUE (organization_id,workspace_id,site_id,id),
            FOREIGN KEY (organization_id,workspace_id,site_id) REFERENCES sites(organization_id,workspace_id,id) ON DELETE RESTRICT,
            """);
        Create(migrationBuilder, "team_members", """
            team_id uuid NOT NULL, account_id uuid NOT NULL,
            UNIQUE (organization_id,workspace_id,team_id,account_id),
            FOREIGN KEY (organization_id,workspace_id,team_id) REFERENCES teams(organization_id,workspace_id,id) ON DELETE RESTRICT,
            FOREIGN KEY (organization_id,workspace_id,account_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            """);
        Create(migrationBuilder, "partner_accounts", """
            partner_id uuid NOT NULL, account_id uuid NOT NULL,
            UNIQUE (organization_id,workspace_id,account_id),
            FOREIGN KEY (organization_id,workspace_id,partner_id) REFERENCES service_partners(organization_id,workspace_id,id) ON DELETE RESTRICT,
            FOREIGN KEY (organization_id,workspace_id,account_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            """);
        Create(migrationBuilder, "partner_sites", """
            partner_account_id uuid NOT NULL, site_id uuid NOT NULL,
            UNIQUE (organization_id,workspace_id,partner_account_id,site_id),
            FOREIGN KEY (organization_id,workspace_id,partner_account_id) REFERENCES partner_accounts(organization_id,workspace_id,id) ON DELETE RESTRICT,
            FOREIGN KEY (organization_id,workspace_id,site_id) REFERENCES sites(organization_id,workspace_id,id) ON DELETE RESTRICT,
            """);
        Create(migrationBuilder,"core_bindings","""
            account_id uuid NOT NULL, tenant_public_id varchar(128) NOT NULL, key_public_id varchar(128) NOT NULL,
            UNIQUE (tenant_public_id,key_public_id),
            FOREIGN KEY (organization_id,workspace_id,account_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            """);
    }

    private static void Create(MigrationBuilder migrations, string table, string fields) =>
        migrations.Sql($"""
            CREATE TABLE {table} (
                id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
                created_by uuid NOT NULL, updated_by uuid NOT NULL, created_at timestamptz NOT NULL,
                updated_at timestamptz NOT NULL, version uuid NOT NULL,
                {fields}
                UNIQUE (organization_id,workspace_id,id),
                CHECK (updated_at >= created_at),
                FOREIGN KEY (organization_id,workspace_id) REFERENCES workspace_scopes ON DELETE RESTRICT,
                FOREIGN KEY (organization_id,workspace_id,created_by) REFERENCES actors ON DELETE RESTRICT,
                FOREIGN KEY (organization_id,workspace_id,updated_by) REFERENCES actors ON DELETE RESTRICT
            );
            CREATE INDEX ix_{table}_created ON {table}(organization_id,workspace_id,created_at,id);
            CREATE INDEX ix_{table}_updated ON {table}(organization_id,workspace_id,updated_at,id);
            """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM partner_accounts) THEN
                RAISE EXCEPTION 'Downgrade would remove partner access restrictions; retire and reconcile accounts first';
            END IF;
        END $$;
        DROP TABLE core_bindings;
        DROP TABLE partner_sites;
        DROP TABLE partner_accounts;
        DROP TABLE team_members;
        DROP TABLE asset_locations;
        ALTER TABLE sites DROP COLUMN customer_id;
        DROP TABLE service_partners;
        DROP TABLE customers;
        DROP TABLE teams;
        DROP TABLE workspace_catalog;
        DROP TABLE organization_catalog;
        """);
}
