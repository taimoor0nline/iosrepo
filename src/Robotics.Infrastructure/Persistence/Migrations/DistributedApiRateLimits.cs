using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000800_DistributedApiRateLimits")]
public sealed class DistributedApiRateLimits : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE api_rate_limit_windows (
            lane smallint NOT NULL CHECK (lane BETWEEN 1 AND 10),
            bucket bytea NOT NULL CHECK (octet_length(bucket) = 32),
            window_until timestamptz NOT NULL,
            used integer NOT NULL CHECK (used BETWEEN 1 AND 100000),
            PRIMARY KEY (lane, bucket)
        );
        CREATE INDEX api_rate_limit_expiry ON api_rate_limit_windows(window_until);
        """);

    protected override void Down(MigrationBuilder migration) =>
        migration.Sql("DROP TABLE api_rate_limit_windows;");
}
