using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222001100_OperationalAlerts")]
public sealed class OperationalAlerts : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE email_outbox DROP CONSTRAINT ck_email_system_recovery;
        ALTER TABLE email_outbox ADD CONSTRAINT ck_email_system_template CHECK(created_by IS NOT NULL OR template IN ('recovery','operational-alert'));
        CREATE TABLE operational_alert_policies (
            organization_id uuid NOT NULL, workspace_id uuid NOT NULL,
            enabled boolean NOT NULL, recipient_id uuid,
            checked_at timestamptz, next_check_at timestamptz,
            lanes jsonb NOT NULL DEFAULT '[]' CHECK (jsonb_typeof(lanes)='array' AND jsonb_array_length(lanes)<=4),
            created_by uuid NOT NULL, created_at timestamptz NOT NULL,
            updated_by uuid NOT NULL, updated_at timestamptz NOT NULL, version uuid NOT NULL,
            PRIMARY KEY(organization_id,workspace_id),
            FOREIGN KEY(organization_id,workspace_id) REFERENCES workspace_scopes ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,recipient_id) REFERENCES identity_accounts ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,created_by) REFERENCES actors ON DELETE RESTRICT,
            FOREIGN KEY(organization_id,workspace_id,updated_by) REFERENCES actors ON DELETE RESTRICT,
            CHECK (NOT enabled OR recipient_id IS NOT NULL AND next_check_at IS NOT NULL)
        );
        CREATE INDEX ix_operational_alert_due ON operational_alert_policies(next_check_at,organization_id,workspace_id) WHERE enabled;
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        DO $$ BEGIN
          IF EXISTS(SELECT 1 FROM operational_alert_policies) OR EXISTS(SELECT 1 FROM email_outbox WHERE template='operational-alert') THEN
            RAISE EXCEPTION 'Refuse to discard operational alert policy evidence';
          END IF;
        END $$;
        DROP TABLE operational_alert_policies;
        ALTER TABLE email_outbox DROP CONSTRAINT ck_email_system_template;
        ALTER TABLE email_outbox ADD CONSTRAINT ck_email_system_recovery CHECK(created_by IS NOT NULL OR template='recovery');
        """);
}
