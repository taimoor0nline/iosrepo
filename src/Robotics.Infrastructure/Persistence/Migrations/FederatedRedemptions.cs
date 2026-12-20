using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261220002400_FederatedRedemptions")]
public sealed class FederatedRedemptions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        ALTER TABLE identity_sessions ADD COLUMN federated boolean NOT NULL DEFAULT false;
        CREATE TABLE federated_redemptions(token_hash bytea PRIMARY KEY CHECK(octet_length(token_hash)=32),expires_at timestamptz NOT NULL);
        CREATE INDEX ix_federated_redemptions_expiry ON federated_redemptions(expires_at);
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM federated_redemptions WHERE expires_at>now()) OR EXISTS(SELECT 1 FROM identity_sessions WHERE federated AND revoked_at IS NULL AND expires_at>now()) THEN
            RAISE EXCEPTION 'Wait for all federated token redemption windows to expire'; END IF; END $$;
        DROP TABLE federated_redemptions;
        ALTER TABLE identity_sessions DROP COLUMN federated;
        """);
}
