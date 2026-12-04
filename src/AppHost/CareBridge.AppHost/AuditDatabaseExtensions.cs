using Aspire.Hosting.Azure;
using CareBridge.Hosting;

namespace CareBridge.AppHost;

/// <summary>
/// The append-only audit log (#84, docs/architecture/audit-log.md): the audit API connects to its database as a login
/// that can only read and insert audit records, not as the owner that migrates it.
/// </summary>
internal static class AuditDatabaseExtensions
{
    /// <summary>The audit API's login: a member of the writer role (SELECT and INSERT on audit_records), nothing more.</summary>
    public const string RuntimeLogin = "carebridge_audit_api";

    /// <summary>The generated password of <see cref="RuntimeLogin"/>, kept in the AppHost's user secrets.</summary>
    public const string RuntimePasswordParameterName = "audit-db-runtime-password";

    /// <summary>
    /// Run mode: the migrator, which connects as the server's superuser (the database owner), creates or updates the
    /// runtime login with a generated password (<c>Audit__Database__RuntimeLogin</c> and <c>__RuntimePassword</c>); the
    /// API's <c>ConnectionStrings__audit-db</c> is replaced by one for that login. The password is an Aspire parameter
    /// generated on first run and persisted in the AppHost's user secrets: never a value in a tracked file.
    /// </summary>
    /// <remarks>
    /// Publish mode is unchanged: Aspire makes each API's managed identity a Microsoft Entra administrator of the
    /// server, so in Azure the audit API could still change records, and the hash chain is what detects it. The Azure
    /// equivalent of the runtime login is a non-administrator Entra principal for the API
    /// (<c>pgaadauth_create_principal_with_oid</c>) granted the writer role; see audit-log.md, section 2.
    /// </remarks>
    /// <param name="audit">The audit context (AddCareBridgeContext).</param>
    /// <param name="postgres">The shared PostgreSQL server.</param>
    /// <returns>The audit context.</returns>
    public static CareBridgeContextResources WithAppendOnlyRuntimeLogin(
        this CareBridgeContextResources audit,
        IResourceBuilder<AzurePostgresFlexibleServerResource> postgres)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(postgres);

        var builder = audit.Api.ApplicationBuilder;
        if (builder.ExecutionContext.IsPublishMode)
        {
            return audit;
        }

        // Letters and digits only, 24 characters: it goes into a connection string unquoted.
        var password = builder.AddParameter(
            RuntimePasswordParameterName,
            new GenerateParameterDefault { MinLength = 24, Special = false },
            secret: true,
            persist: true);

        audit.Migrator
            .WithEnvironment("Audit__Database__RuntimeLogin", RuntimeLogin)
            .WithEnvironment("Audit__Database__RuntimePassword", password);

        // Replaces the owner's connection string that AddCareBridgeContext's WithReference set: a later callback wins.
        var server = postgres.Resource;
        audit.Api.WithEnvironment(
            $"ConnectionStrings__{audit.Database.Resource.Name}",
            ReferenceExpression.Create(
                $"Host={server.Host};Port={server.Port};Username={RuntimeLogin};Password={password};Database={audit.Database.Resource.DatabaseName}"));

        return audit;
    }
}
