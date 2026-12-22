using System.Net.Security;
using Npgsql;

namespace Robotics.Infrastructure.Persistence;

/// <summary>Strict, ticket-based PostgreSQL connections for one service identity.</summary>
public static class KerberosRegistry
{
    public static NpgsqlDataSourceBuilder Configure(string? connection, bool migrating)
    {
        NpgsqlConnectionStringBuilder settings;
        try
        {
            settings = new NpgsqlConnectionStringBuilder(connection ?? "");
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or InvalidCastException)
        {
            // Connection-string parsing errors can include credential values.
            throw new InvalidOperationException("Invalid Kerberos registry connection settings.");
        }

        if (string.IsNullOrWhiteSpace(settings.Host) || settings.Host.StartsWith('/') ||
            settings.Host.StartsWith('@') || string.IsNullOrWhiteSpace(settings.Database) ||
            string.IsNullOrWhiteSpace(settings.Username) || string.IsNullOrWhiteSpace(settings.KerberosServiceName))
            throw new InvalidOperationException("Kerberos requires a database hostname, database, user and service name.");
        if (settings.Password is not null || settings.Passfile is not null ||
            settings.RequireAuth is not (null or "GSS") ||
            (settings.ShouldSerialize("GSS Encryption Mode") && settings.GssEncryptionMode != GssEncryptionMode.Require) ||
            settings.SslMode is not (SslMode.Disable or SslMode.Prefer))
            throw new InvalidOperationException("Kerberos registry connections require GSS authentication and encryption without password or TLS settings.");

        settings.GssEncryptionMode = GssEncryptionMode.Require;
        settings.RequireAuth = "GSS";
        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString);
        builder.UseNegotiateOptionsCallback(options =>
        {
            options.Package = "Kerberos";
            options.RequireMutualAuthentication = true;
            options.RequiredProtectionLevel = ProtectionLevel.EncryptAndSign;
        });
        // A hostgssenc rule can still use trust. Verify the server authenticated
        // the principal once per physical connection, before it enters the pool.
        builder.UsePhysicalConnectionInitializer(
            connection => Verify(connection, migrating, useAsync: false).GetAwaiter().GetResult(),
            connection => Verify(connection, migrating, useAsync: true));
        return builder;
    }

    static async Task Verify(NpgsqlConnection connection, bool migrating, bool useAsync)
    {
        using var check = connection.CreateCommand();
        check.CommandText = """
            SELECT CASE
                WHEN g.gss_authenticated IS NOT TRUE OR g.encrypted IS NOT TRUE OR g.principal IS NULL
                    THEN 'unauthenticated'
                WHEN @migrating THEN 'ok'
                WHEN current_user <> session_user OR r.rolsuper OR r.rolcreatedb OR r.rolcreaterole
                    OR r.rolreplication OR r.rolbypassrls
                    OR pg_catalog.has_database_privilege(current_database(), 'CREATE')
                    OR pg_catalog.has_schema_privilege('public', 'CREATE')
                    OR EXISTS (SELECT FROM pg_catalog.pg_auth_members m WHERE m.member = r.oid)
                    OR EXISTS (SELECT FROM pg_catalog.pg_class c WHERE c.relowner = r.oid)
                    OR EXISTS (SELECT FROM pg_catalog.pg_database d
                               WHERE d.datname = current_database() AND d.datdba = r.oid)
                    THEN 'privileged'
                ELSE 'ok'
            END
            FROM pg_catalog.pg_stat_gssapi g CROSS JOIN pg_catalog.pg_roles r
            WHERE g.pid = pg_catalog.pg_backend_pid() AND r.rolname = session_user
            """;
        check.Parameters.AddWithValue("migrating", migrating);
        check.CommandTimeout = 5;
        var status = useAsync ? await check.ExecuteScalarAsync().ConfigureAwait(false) : check.ExecuteScalar();
        if (status is "privileged")
            throw new NpgsqlException("Kerberos runtime requires an unprivileged registry login.");
        if (status is not "ok")
            throw new NpgsqlException("PostgreSQL did not confirm encrypted Kerberos authentication.");
    }
}
