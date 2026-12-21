using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000300_WorkspaceRoles")]
public sealed class WorkspaceRoles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- The required primary role remains on identity_accounts for existing clients.
        CREATE TABLE identity_account_roles (
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL, account_id uuid NOT NULL, role_id uuid NOT NULL,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            PRIMARY KEY (organization_id, workspace_id, account_id, role_id),
            FOREIGN KEY (organization_id, workspace_id, account_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, role_id) REFERENCES identity_roles ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, created_by) REFERENCES actors ON DELETE RESTRICT
        );
        CREATE INDEX ix_account_roles_by_role ON identity_account_roles(organization_id, workspace_id, role_id, account_id);

        -- Keep previous administration capabilities explicit and independently editable.
        UPDATE identity_roles SET permissions = ARRAY(
            SELECT DISTINCT grant_name FROM unnest(permissions ||
                ARRAY['engineering.manage','advisory.manage','invitations.manage']) grant_name ORDER BY grant_name
        ), version=gen_random_uuid() WHERE 'identity.manage'=ANY(permissions);

        CREATE FUNCTION identity_permissions(org uuid, work uuid, account uuid)
        RETURNS text[] LANGUAGE SQL STABLE SECURITY INVOKER AS $$
          SELECT ARRAY(
            SELECT DISTINCT grant_name
            FROM (
                SELECT role_id FROM identity_accounts WHERE (organization_id,workspace_id,id)=(org,work,account)
                UNION ALL
                SELECT role_id FROM identity_account_roles WHERE (organization_id,workspace_id,account_id)=(org,work,account)
            ) assignments
            JOIN identity_roles r ON (r.organization_id,r.workspace_id,r.id)=(org,work,assignments.role_id)
            CROSS JOIN LATERAL unnest(r.permissions) grant_name
            ORDER BY grant_name)
        $$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS(SELECT 1 FROM identity_account_roles) THEN
                RAISE EXCEPTION 'Reassign supplemental roles before reverting the workspace role migration.';
            END IF;
        END $$;
        DROP FUNCTION identity_permissions(uuid,uuid,uuid);
        DROP TABLE identity_account_roles;
        UPDATE identity_roles SET permissions = ARRAY(
            SELECT grant_name FROM unnest(permissions) grant_name
            WHERE grant_name NOT IN ('engineering.manage','advisory.manage','invitations.manage')
        ), version=gen_random_uuid() WHERE permissions && ARRAY['engineering.manage','advisory.manage','invitations.manage'];
        """);
}
