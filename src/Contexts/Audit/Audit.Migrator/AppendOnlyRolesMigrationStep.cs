using Audit.Api.Infrastructure.Persistence;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Audit.Migrator;

/// <summary>The runtime login the migrator creates for the API (<c>Audit:Database</c>).</summary>
public sealed class AuditDatabaseOptions
{
    /// <summary>
    /// Gets or sets the API's login: a lowercase PostgreSQL role name. Default <see cref="AppendOnlyAccess.DefaultRuntimeLogin"/>.
    /// </summary>
    public string RuntimeLogin { get; set; } = AppendOnlyAccess.DefaultRuntimeLogin;

    /// <summary>
    /// Gets or sets the API's password. The AppHost passes a generated secret parameter; it is never committed. Without
    /// one the migrator creates no login (in Azure the API signs in with its managed identity instead).
    /// </summary>
    public string? RuntimePassword { get; set; }
}

/// <summary>
/// The migration step that completes the append-only access after Wolverine's message store exists: it gives
/// <see cref="AppendOnlyAccess.WriterRole"/> the ordinary rights on Wolverine's inbox and outbox tables (the API must
/// mark messages handled and delete them), and creates or updates the API's runtime login as a member of that role. The
/// rights on <c>audit_records</c> itself (read and insert only) are the EF Core migration's, so they are in the
/// migration history. Idempotent: it runs on every migrator start (docs/architecture/audit-log.md, section 2).
/// </summary>
/// <param name="options">The runtime login.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class AppendOnlyRolesMigrationStep(
    IOptions<AuditDatabaseOptions> options,
    ILogger<AppendOnlyRolesMigrationStep> logger)
    : IMigrationStep<AuditDbContext>
{
    /// <summary>The session setting that carries the password into the <c>DO</c> block, local to the transaction.</summary>
    private const string PasswordSetting = "carebridge.audit_runtime_password";

    /// <summary>The grants on Wolverine's schema: every table and sequence it holds now, so re-run after an upgrade.</summary>
    internal const string GrantMessageStoreSql =
        $"""
        GRANT USAGE ON SCHEMA {CareBridgeMessagingOptions.DefaultSchema} TO {AppendOnlyAccess.WriterRole};
        GRANT SELECT, INSERT, UPDATE, DELETE, TRUNCATE ON ALL TABLES IN SCHEMA {CareBridgeMessagingOptions.DefaultSchema} TO {AppendOnlyAccess.WriterRole};
        GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA {CareBridgeMessagingOptions.DefaultSchema} TO {AppendOnlyAccess.WriterRole};
        GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA {CareBridgeMessagingOptions.DefaultSchema} TO {AppendOnlyAccess.WriterRole};
        """;

    public async Task MigrateAsync(AuditDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The migration created the role; a database restored without its server's roles gets it back here.
        await context.Database.ExecuteSqlRawAsync(AppendOnlyAccess.CreateWriterRoleSql, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(GrantMessageStoreSql, cancellationToken);

        var settings = options.Value;
        if (string.IsNullOrEmpty(settings.RuntimePassword))
        {
            LogNoRuntimeLogin(AppendOnlyAccess.SectionName);
            return;
        }

        if (!AppendOnlyAccess.IsValidRoleName(settings.RuntimeLogin))
        {
            throw new InvalidOperationException(
                $"{AppendOnlyAccess.SectionName}:RuntimeLogin must be a lowercase PostgreSQL role name (letters, digits, underscores).");
        }

        await EnsureRuntimeLoginAsync(context, settings.RuntimeLogin, settings.RuntimePassword, cancellationToken);
        LogRuntimeLogin(settings.RuntimeLogin, AppendOnlyAccess.WriterRole);
    }

    /// <summary>
    /// Creates the login, or resets its password, and makes it a member of the writer role, in one transaction. It refuses
    /// a login that is the owner itself or a superuser, which no grant could restrict. The
    /// password travels as a parameter into a transaction-local setting and is quoted by PostgreSQL itself
    /// (<c>format('%L')</c>): it never appears in the SQL text or in the logs. The login name is checked against
    /// <see cref="AppendOnlyAccess.IsValidRoleName"/> and quoted with <c>format('%I')</c>.
    /// </summary>
    private static async Task EnsureRuntimeLoginAsync(AuditDbContext context, string login, string password, CancellationToken cancellationToken)
    {
        var ensureLogin =
            $"""
            DO $$
            BEGIN
                IF EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{login}' AND (rolsuper OR rolbypassrls OR rolname = current_user)) THEN
                    RAISE EXCEPTION 'The runtime login % is the owner, a superuser or bypasses row security: choose another name.', '{login}';
                ELSIF EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = '{login}') THEN
                    EXECUTE format('ALTER ROLE %I WITH LOGIN PASSWORD %L', '{login}', current_setting('{PasswordSetting}'));
                ELSE
                    BEGIN
                        EXECUTE format('CREATE ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS PASSWORD %L', '{login}', current_setting('{PasswordSetting}'));
                    EXCEPTION
                        WHEN duplicate_object OR unique_violation THEN
                            EXECUTE format('ALTER ROLE %I WITH LOGIN PASSWORD %L', '{login}', current_setting('{PasswordSetting}'));
                    END;
                END IF;

                EXECUTE format('GRANT %I TO %I', '{AppendOnlyAccess.WriterRole}', '{login}');
            END
            $$;
            """;

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync($"SELECT set_config({PasswordSetting}, {password}, true)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(ensureLogin, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No runtime password in {Section}: no runtime login created (the API signs in with its own identity).")]
    private partial void LogNoRuntimeLogin(string section);

    [LoggerMessage(Level = LogLevel.Information, Message = "Runtime login {Login} is a member of {Role}: it can read and insert audit records only.")]
    private partial void LogRuntimeLogin(string login, string role);
}
