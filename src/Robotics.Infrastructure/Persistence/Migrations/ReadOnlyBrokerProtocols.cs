using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;
[DbContext(typeof(RegistryDbContext))]
[Migration("20261220001100_ReadOnlyBrokerProtocols")]
public sealed class ReadOnlyBrokerProtocols:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE observation_channels DROP CONSTRAINT observation_channels_protocol_check;
        ALTER TABLE observation_channels ADD CONSTRAINT observation_channels_protocol_check CHECK(protocol IN ('opc-ua','modbus-tcp','mqtt','modbus-rtu'));
        """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
        ALTER TABLE observation_channels DROP CONSTRAINT observation_channels_protocol_check;
        ALTER TABLE observation_channels ADD CONSTRAINT observation_channels_protocol_check CHECK(protocol IN ('opc-ua','modbus-tcp','mqtt'));
        """);
}
