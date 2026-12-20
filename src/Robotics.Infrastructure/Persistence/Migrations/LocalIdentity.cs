using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

// Identity uses explicit parameterized SQL and a migration-managed schema; the registry EF model is unchanged.
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000300_LocalIdentity")]
public sealed class LocalIdentity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE identity_roles (
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL, id uuid NOT NULL,
            name varchar(100) NOT NULL, permissions text[] NOT NULL,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
            PRIMARY KEY (organization_id, workspace_id, id),
            UNIQUE (organization_id, workspace_id, name),
            FOREIGN KEY (organization_id, workspace_id) REFERENCES workspace_scopes ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, created_by) REFERENCES actors ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, updated_by) REFERENCES actors ON DELETE RESTRICT
        );
        CREATE TABLE identity_accounts (
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL, id uuid NOT NULL,
            username varchar(100) NOT NULL UNIQUE, password_hash bytea NOT NULL, password_salt bytea NOT NULL,
            role_id uuid NOT NULL, enabled boolean NOT NULL,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
            PRIMARY KEY (organization_id, workspace_id, id),
            FOREIGN KEY (organization_id, workspace_id, id) REFERENCES actors ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, role_id) REFERENCES identity_roles ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, created_by) REFERENCES actors ON DELETE RESTRICT,
            FOREIGN KEY (organization_id, workspace_id, updated_by) REFERENCES actors ON DELETE RESTRICT,
            CHECK (octet_length(password_hash)=64 AND octet_length(password_salt)=32)
        );
        CREATE TABLE identity_sessions (
            id uuid PRIMARY KEY, organization_id uuid NOT NULL, workspace_id uuid NOT NULL, account_id uuid NOT NULL,
            token_hash bytea NOT NULL UNIQUE, issued_at timestamptz NOT NULL, expires_at timestamptz NOT NULL,
            revoked_at timestamptz NULL,
            FOREIGN KEY (organization_id, workspace_id, account_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            CHECK (octet_length(token_hash)=32 AND expires_at > issued_at)
        );
        CREATE INDEX ix_identity_sessions_account ON identity_sessions (organization_id, workspace_id, account_id);
        CREATE INDEX ix_identity_sessions_expiry ON identity_sessions (expires_at);
        CREATE TABLE identity_events (
            id uuid PRIMARY KEY, organization_id uuid NULL, workspace_id uuid NULL, actor_id uuid NULL,
            target_id uuid NULL, action varchar(40) NOT NULL, occurred_at timestamptz NOT NULL,
            correlation_id uuid NOT NULL
        );
        CREATE INDEX ix_identity_events_scope_time ON identity_events (organization_id, workspace_id, occurred_at);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE identity_events;
        DROP TABLE identity_sessions;
        DROP TABLE identity_accounts;
        DROP TABLE identity_roles;
        """);
}
