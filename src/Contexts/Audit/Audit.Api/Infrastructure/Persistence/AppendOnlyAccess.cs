using System.Text.RegularExpressions;

namespace Audit.Api.Infrastructure.Persistence;

/// <summary>
/// The database roles that make the audit log append-only (docs/architecture/audit-log.md, section 2).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>
/// <b>Owner</b>: the migrator's login. It owns every table, applies the migrations and creates Wolverine's tables.
/// </description></item>
/// <item><description>
/// <b><see cref="WriterRole"/></b> (<c>NOLOGIN</c>): <c>SELECT</c> and <c>INSERT</c> on <c>audit_records</c> and nothing
/// else on it, granted by the migration <c>AppendOnlyAuditRecords</c>; the ordinary read and write rights on Wolverine's
/// inbox and outbox tables, granted by the migrator after it creates them (<c>Audit.Migrator</c>). PUBLIC has no right
/// on the audit table.
/// </description></item>
/// <item><description>
/// <b>Runtime login</b>: the login the API connects as, a member of <see cref="WriterRole"/>. Locally the migrator
/// creates it from <c>Audit:Database:RuntimeLogin</c> and <c>Audit:Database:RuntimePassword</c> (an AppHost
/// parameter, generated and never committed). In Azure it is the API's managed identity (see the document).
/// </description></item>
/// </list>
/// The owner and a superuser can still change rows: the hash chain is what makes such a change visible.
/// </remarks>
public static partial class AppendOnlyAccess
{
    /// <summary>The group role the API's login belongs to. Cluster-wide, like every PostgreSQL role.</summary>
    public const string WriterRole = "carebridge_audit_writer";

    /// <summary>The configuration section of the runtime login.</summary>
    public const string SectionName = "Audit:Database";

    /// <summary>The default runtime login name.</summary>
    public const string DefaultRuntimeLogin = "carebridge_audit_api";

    /// <summary>
    /// Creates <see cref="WriterRole"/> if it does not exist yet. Safe to run concurrently from several databases of one
    /// server (the tests do): a role created meanwhile by another session is not an error.
    /// </summary>
    public const string CreateWriterRoleSql =
        $"""
        DO $$
        BEGIN
            IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{WriterRole}') THEN
                CREATE ROLE {WriterRole} NOLOGIN;
            END IF;
        EXCEPTION
            WHEN duplicate_object OR unique_violation THEN NULL;
        END
        $$;
        """;

    /// <summary>The grants of the migration <c>AppendOnlyAuditRecords</c>: read and insert, nothing else.</summary>
    public const string GrantAppendOnlySql =
        $"""
        REVOKE ALL ON TABLE {AuditRecordConfiguration.TableName} FROM PUBLIC;
        REVOKE ALL ON TABLE {AuditRecordConfiguration.TableName} FROM {WriterRole};
        GRANT USAGE ON SCHEMA public TO {WriterRole};
        GRANT SELECT, INSERT ON TABLE {AuditRecordConfiguration.TableName} TO {WriterRole};
        """;

    /// <summary>
    /// Whether the connected role may change or remove audit records: <see langword="true"/> for the owner or a superuser,
    /// <see langword="false"/> for a member of <see cref="WriterRole"/> only.
    /// </summary>
    public const string CanChangeRecordsSql =
        $"""
        SELECT has_table_privilege('{AuditRecordConfiguration.TableName}', 'UPDATE')
            OR has_table_privilege('{AuditRecordConfiguration.TableName}', 'DELETE')
            OR has_table_privilege('{AuditRecordConfiguration.TableName}', 'TRUNCATE')
        """;

    /// <summary>Checks whether a name is a safe, unquoted PostgreSQL role name: lowercase letters, digits and underscores.</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool IsValidRoleName(string? name) => name is not null && RoleNamePattern().IsMatch(name);

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex RoleNamePattern();
}
