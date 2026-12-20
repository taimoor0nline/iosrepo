using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000400_IdentityAdministration")]
public sealed class IdentityAdministration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE identity_accounts
            ALTER COLUMN password_hash DROP NOT NULL, ALTER COLUMN password_salt DROP NOT NULL,
            ADD COLUMN recovery_hash bytea UNIQUE, ADD COLUMN recovery_expires_at timestamptz,
            ADD COLUMN failed_attempts integer NOT NULL DEFAULT 0 CHECK (failed_attempts >= 0),
            ADD COLUMN locked_until timestamptz,
            ADD COLUMN deleted_at timestamptz, ADD COLUMN deleted_by uuid,
            ADD CONSTRAINT fk_accounts_deleted_by FOREIGN KEY(organization_id,workspace_id,deleted_by)
                REFERENCES actors ON DELETE RESTRICT,
            ADD CONSTRAINT ck_account_password_pair CHECK ((password_hash IS NULL) = (password_salt IS NULL)),
            ADD CONSTRAINT ck_account_recovery CHECK ((recovery_hash IS NULL) = (recovery_expires_at IS NULL)
                AND (recovery_hash IS NULL OR octet_length(recovery_hash)=32)),
            ADD CONSTRAINT ck_account_deleted CHECK ((deleted_at IS NULL) = (deleted_by IS NULL)
                AND (deleted_at IS NULL OR NOT enabled));
        CREATE INDEX ix_accounts_scope_role ON identity_accounts(organization_id,workspace_id,role_id);
        CREATE INDEX ix_accounts_scope_created ON identity_accounts(organization_id,workspace_id,created_at,id);
        CREATE INDEX ix_accounts_scope_updated ON identity_accounts(organization_id,workspace_id,updated_at,id);
        CREATE INDEX ix_roles_scope_created ON identity_roles(organization_id,workspace_id,created_at,id);
        CREATE INDEX ix_roles_scope_updated ON identity_roles(organization_id,workspace_id,updated_at,id);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$
        BEGIN
            IF EXISTS(SELECT 1 FROM identity_accounts WHERE password_hash IS NULL OR deleted_at IS NOT NULL) THEN
                RAISE EXCEPTION 'Cannot downgrade while service or retired identities exist';
            END IF;
        END $$;
        DROP INDEX ix_accounts_scope_role, ix_accounts_scope_created, ix_accounts_scope_updated,
            ix_roles_scope_created, ix_roles_scope_updated;
        ALTER TABLE identity_accounts ALTER COLUMN password_hash SET NOT NULL, ALTER COLUMN password_salt SET NOT NULL,
            DROP CONSTRAINT ck_account_password_pair, DROP COLUMN recovery_hash, DROP COLUMN recovery_expires_at,
            DROP COLUMN failed_attempts, DROP COLUMN locked_until, DROP COLUMN deleted_at, DROP COLUMN deleted_by;
        """);
}
