# Kerberos for the PostgreSQL registry

Use this option for the Linux API and migration job. Browser identity, workspace permissions and CorePlatform SSO stay separate. Leaving `AXONFORGE_REGISTRY_AUTH` unset preserves the existing database configuration.

## Client policy

Set `AXONFORGE_REGISTRY_AUTH=kerberos` and supply the usual private `AXONFORGE_REGISTRY_CONNECTION_FILE` or `ConnectionStrings__Registry`. Include Host, Database and Username. Set `Kerberos Service Name` only when the database principal uses a service name other than `postgres`. Omit passwords, passfiles and TLS options. This mode requires [GSS session encryption](https://www.npgsql.org/doc/security.html) and Kerberos mutual authentication. Each new physical connection checks the server's `pg_stat_gssapi` entry. A PostgreSQL rule that encrypts the session but skips authentication fails this check.

Only `--migrate` permits an owner account. For all other operations use a dedicated login with no role memberships, owned relations, database or schema creation rights, administrative flags or database ownership. Apply [runtime grants](../../deploy/runtime-grants.sql) after migration. On a non-containerized host install the GSSAPI runtime library, set `KRB5_CONFIG` to the realm configuration and `KRB5CCNAME` to the private `FILE:/absolute/path/client.ccache` for that process.

## Compose setup

Start from the [standard deployment and recovery settings](../planning/int25-release-recovery.md). Retain the private `AXONFORGE_DB_PASSWORD_FILE` required by the base PostgreSQL image for initialization. Use independent files and directories outside the source tree. Each container must have read access only to its own material. Protect files on the host using the numeric owner required by the selected image and any user namespace mapping.

| Host variable | Contents |
| --- | --- |
| `AXONFORGE_REGISTRY_CONNECTION_HOST_FILE` | `Host=db;Database=axonforge;Username=axonforge` |
| `AXONFORGE_RUNTIME_CONNECTION_HOST_FILE` | `Host=db;Database=axonforge;Username=axonforge_runtime` |
| `AXONFORGE_KRB5_DB_DIR` | Server `krb5.conf`, `postgres.keytab`, `pg_hba.conf`, `pg_ident.conf` readable by the database process |
| `AXONFORGE_KRB5_MIGRATE_DIR` | Client `krb5.conf` and the migration account's `client.ccache` |
| `AXONFORGE_KRB5_API_DIR` | Client `krb5.conf` and the restricted account's `client.ccache` |

Use a realm-approved database service principal matching the exact client hostname. The example uses `postgres/db@EXAMPLE.COM` on a private single-deployment realm. For shared realms use a unique service DNS name and matching network alias per deployment. Configure `default_realm`, `dns_canonicalize_hostname = false` and `rdns = false` in the client configuration to preserve the selected name. Keep the clocks synchronized. Only the database receives the matching server keytab.

Adapt these [PostgreSQL GSS rules](https://www.postgresql.org/docs/16/gssapi-auth.html) to your principals. The local peer map supports the image's temporary initialization server and operator-run backup and recovery commands on the private Unix socket. Restrict Docker access accordingly. The TCP rules require an encrypted connection and an explicit principal mapping.

**pg_hba.conf**

```text
local      all       axonforge                         peer map=operator
hostgssenc axonforge axonforge,axonforge_runtime all   gss include_realm=1 krb_realm=EXAMPLE.COM map=registry
host       all       all                         all   reject
```

**pg_ident.conf**

```text
operator postgres                       axonforge
operator root                           axonforge
registry axonforge-owner@EXAMPLE.COM    axonforge
registry axonforge-runtime@EXAMPLE.COM  axonforge_runtime
```

## Issue and rotate tickets

Run the helper on a Linux credential host with MIT Kerberos tools supporting `kvno --out-cache`, GNU coreutils and access to the realm. Keep both client keytabs outside all mounted directories. Run each command as the owner of that client's keytab and private directory (mode 0700). The credential host must have a working realm configuration. The migration container has no external network route, so a ticket-granting ticket alone is insufficient.

```bash
bash deploy/refresh-kerberos-cache.sh "$AXONFORGE_KRB5_MIGRATE_DIR" \
  /private/issuer/owner.keytab axonforge-owner@EXAMPLE.COM postgres/db@EXAMPLE.COM
bash deploy/refresh-kerberos-cache.sh "$AXONFORGE_KRB5_API_DIR" \
  /private/issuer/runtime.keytab axonforge-runtime@EXAMPLE.COM postgres/db@EXAMPLE.COM
```

Schedule refresh on the host before service-ticket expiry and before each migration. Alert on nonzero exit. The helper replaces the service ticket atomically and preserves the old cache on failure. Existing pooled sessions can outlive a ticket. Check a fresh connection after rotation and restart the API if immediate reconnection is required. Keep the same directory mounted when replacing a cache file.

## Start and verify

For an existing deployment take a verified backup, retain the old configuration and stop the API before switching authentication. For integrated deployments include `-f deploy/compose.integrated.yaml` before the Kerberos overlay and use `--mode integrated` for the release check.

```bash
stack=(docker compose -f deploy/compose.yaml -f deploy/compose.kerberos.yaml)
"${stack[@]}" config --quiet
"${stack[@]}" build
"${stack[@]}" up -d --wait db
"${stack[@]}" run --rm --no-deps migrate
# On a new database have the DBA create the restricted LOGIN axonforge_runtime first.
"${stack[@]}" exec -T db psql -X -v ON_ERROR_STOP=1 -U axonforge -d axonforge < deploy/runtime-grants.sql
"${stack[@]}" up -d
python3 deploy/check_release.py --mode standalone --kerberos
```

The release check verifies container topology, read-only mounts and health. Check the server's `pg_stat_gssapi` for the expected principal, `gss_authenticated` and `encrypted` on active API connections. For rollback stop the API, restore the previous connection files and database authentication policy, and recreate the services without the Kerberos overlay. Preserve the database volume. Changing the initialization password file alone does not change an existing database login.

## Local regression

An isolated unprivileged Linux runner needs MIT KDC, local admin and user tools, GSS-enabled PostgreSQL 16 or later with server and client utilities in PATH, .NET 10, Python 3 and OpenSSL. From the repository root run the following commands.

```bash
dotnet publish src/Robotics.Api/Robotics.Api.csproj -c Release -o "$PWD/src/Robotics.Api/bin/kerberos"
CI=true AXONFORGE_TEST_API_DLL="$PWD/src/Robotics.Api/bin/kerberos/Robotics.Api.dll" \
  bash tests/deploy/kerberos-smoke.sh
python3 -m unittest discover -s tests/deploy
```

The fixture creates a temporary local realm and database. It stops the KDC after issuing service tickets, checks rotation and failed renewal, migrates as owner and bootstraps as the restricted login. It rejects owner reuse, a mismatched principal, a missing ticket and encrypted transport without authentication. No external realm or equipment is used.

On 22 December 2026 the published Linux API passed this regression against PostgreSQL 16.16 and 17.12 with a disposable MIT realm. All 195 .NET and 31 deployment tests passed. Docker Compose rendered both profile combinations. The container build and customer realm were outside this run.
