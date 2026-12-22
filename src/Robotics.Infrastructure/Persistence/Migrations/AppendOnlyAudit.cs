using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Robotics.Infrastructure.Persistence.Migrations;

[DbContext(typeof(RegistryDbContext))]
[Migration("20261222000600_AppendOnlyAudit")]
public sealed class AppendOnlyAudit : Migration
{
    // Existing evidence and usage row guards continue to protect actual row changes;
    // statement guards close TRUNCATE and the histories that lacked database enforcement.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION public.reject_history_rewrite() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog AS $$
            BEGIN
                RAISE EXCEPTION 'History is append-only' USING ERRCODE='check_violation';
            END $$;
            REVOKE ALL ON FUNCTION public.reject_history_rewrite() FROM PUBLIC;
            """);
        foreach (var table in new[] { "identity_events", "registry_audit_events",
                                      "purged_observation_keys", "retention_schedule_runs" })
            migrationBuilder.Sql($"""
                CREATE TRIGGER history_rewrite_guard BEFORE UPDATE OR DELETE OR TRUNCATE ON public.{table}
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_history_rewrite();
                """);
        foreach (var table in new[] { "pilot_transitions", "stored_evidence_artifacts", "simulation_capture_usage" })
            migrationBuilder.Sql($"""
                CREATE TRIGGER history_rewrite_guard BEFORE TRUNCATE ON public.{table}
                    FOR EACH STATEMENT EXECUTE FUNCTION public.reject_history_rewrite();
                """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "identity_events", "registry_audit_events", "purged_observation_keys",
                                      "retention_schedule_runs", "pilot_transitions", "stored_evidence_artifacts",
                                      "simulation_capture_usage" })
            migrationBuilder.Sql($"DROP TRIGGER history_rewrite_guard ON public.{table};");
        migrationBuilder.Sql("DROP FUNCTION public.reject_history_rewrite();");
    }
}
