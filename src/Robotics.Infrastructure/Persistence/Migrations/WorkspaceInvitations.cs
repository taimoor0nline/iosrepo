using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000500_WorkspaceInvitations")]
public sealed class WorkspaceInvitations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE identity_invitations (
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL, id uuid NOT NULL,
            username varchar(100) NOT NULL, display_name varchar(200) NOT NULL,
            -- Preserve the original assignment when an unassigned role is subsequently changed or deleted.
            role_id uuid NOT NULL, role_name varchar(100) NOT NULL, role_version uuid NOT NULL,
            token_hash bytea UNIQUE, expires_at timestamptz NOT NULL,
            accepted_by uuid, revoked boolean NOT NULL DEFAULT false,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
            PRIMARY KEY (organization_id, workspace_id, id),
            FOREIGN KEY (organization_id, workspace_id, created_by) REFERENCES identity_accounts ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, updated_by) REFERENCES identity_accounts ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, accepted_by) REFERENCES identity_accounts ON DELETE RESTRICT,
            CHECK (expires_at > created_at AND octet_length(token_hash) = 32),
            CHECK ((token_hash IS NULL) = (revoked OR accepted_by IS NOT NULL)),
            CHECK (NOT revoked OR accepted_by IS NULL)
        );
        CREATE INDEX ix_invitations_pending ON identity_invitations(organization_id, workspace_id, username, expires_at)
            WHERE token_hash IS NOT NULL;
        CREATE INDEX ix_invitations_issuer ON identity_invitations(organization_id, workspace_id, created_by, created_at);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE identity_invitations;");
}
