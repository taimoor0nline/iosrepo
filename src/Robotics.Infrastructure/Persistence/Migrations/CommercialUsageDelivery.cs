using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261221003400_CommercialUsageDelivery")]
public sealed class CommercialUsageDelivery:Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
      CREATE TABLE capture_usage_delivery(
        event_id uuid PRIMARY KEY REFERENCES simulation_capture_usage(id),
        tenant_id uuid NOT NULL, metric_code varchar(100) NOT NULL,
        attempts integer NOT NULL DEFAULT 0 CHECK(attempts>=0),
        last_attempt_at timestamptz, accepted_at timestamptz
      );
      CREATE FUNCTION guard_usage_delivery() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
        IF TG_OP='DELETE' THEN RAISE EXCEPTION 'Usage delivery cannot be deleted' USING ERRCODE='check_violation'; END IF;
        IF NEW.event_id<>OLD.event_id OR NEW.tenant_id<>OLD.tenant_id OR NEW.metric_code<>OLD.metric_code OR
           (OLD.accepted_at IS NOT NULL AND NEW.accepted_at IS DISTINCT FROM OLD.accepted_at) OR NEW.attempts<OLD.attempts
        THEN RAISE EXCEPTION 'Usage delivery identity and acceptance are immutable' USING ERRCODE='check_violation'; END IF;
        RETURN NEW;
      END $$;
      CREATE TRIGGER usage_delivery_guard BEFORE UPDATE OR DELETE ON capture_usage_delivery FOR EACH ROW EXECUTE FUNCTION guard_usage_delivery();
      """);
    protected override void Down(MigrationBuilder m)=>m.Sql("""
      DO $$ BEGIN IF EXISTS(SELECT 1 FROM capture_usage_delivery) THEN RAISE EXCEPTION 'Downgrade would discard delivery evidence'; END IF; END $$;
      DROP TABLE capture_usage_delivery;DROP FUNCTION guard_usage_delivery();
      """);
}
