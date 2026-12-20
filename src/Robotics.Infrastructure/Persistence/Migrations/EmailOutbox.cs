using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220000500_EmailOutbox")]
public sealed class EmailOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE identity_accounts ADD COLUMN verified_email varchar(254);
        CREATE TABLE email_outbox (
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL, id uuid NOT NULL,
            target_id uuid NOT NULL, recipient varchar(254) NOT NULL, template varchar(40) NOT NULL,
            payload bytea, recovery_hash bytea, expires_at timestamptz NOT NULL,
            status varchar(12) NOT NULL CHECK (status IN ('queued','sent','failed','expired')),
            attempts integer NOT NULL DEFAULT 0 CHECK (attempts BETWEEN 0 AND 5),
            next_attempt_at timestamptz NOT NULL,
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid, updated_at timestamptz NOT NULL, version uuid NOT NULL,
            PRIMARY KEY(organization_id,workspace_id,id),
            FOREIGN KEY(organization_id,workspace_id,target_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors ON DELETE RESTRICT,
            CHECK ((status='queued') = (payload IS NOT NULL)),
            CHECK ((template='recovery') = (recovery_hash IS NOT NULL))
        );
        CREATE INDEX ix_email_due ON email_outbox(next_attempt_at,id) WHERE status='queued';
        CREATE INDEX ix_email_scope_created ON email_outbox(organization_id,workspace_id,created_at,id);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
          IF EXISTS(SELECT 1 FROM email_outbox) OR EXISTS(SELECT 1 FROM identity_accounts WHERE verified_email IS NOT NULL) THEN
            RAISE EXCEPTION 'Refuse to discard email delivery history or verified recipients';
          END IF;
        END $$;
        DROP TABLE email_outbox;
        ALTER TABLE identity_accounts DROP COLUMN verified_email;
        """);
}
