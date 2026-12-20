using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002300_PublicRecoveryAudit")]
public sealed class PublicRecoveryAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE email_outbox ALTER COLUMN created_by DROP NOT NULL;
        ALTER TABLE email_outbox ADD CONSTRAINT ck_email_system_recovery CHECK(created_by IS NOT NULL OR template='recovery');
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM email_outbox WHERE created_by IS NULL) THEN
            RAISE EXCEPTION 'Refuse to fabricate an actor for public recovery history'; END IF; END $$;
        ALTER TABLE email_outbox DROP CONSTRAINT ck_email_system_recovery;
        ALTER TABLE email_outbox ALTER COLUMN created_by SET NOT NULL;
        """);
}
