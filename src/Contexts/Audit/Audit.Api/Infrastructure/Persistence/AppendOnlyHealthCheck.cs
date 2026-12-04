using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Audit.Api.Infrastructure.Persistence;

/// <summary>
/// Reports whether the API's database role can change audit records. Healthy when it can only read and insert them
/// (a member of <see cref="AppendOnlyAccess.WriterRole"/>, as the AppHost runs it); Degraded when it could update, delete
/// or truncate them, for example when it connects as the owner. A degraded API still serves and still detects
/// tampering through the hash chain, but the log is no longer append-only at the database level, which the dashboard
/// and the readiness probe show instead of hiding (docs/architecture/audit-log.md).
/// </summary>
/// <param name="db">The context.</param>
internal sealed class AppendOnlyHealthCheck(AuditDbContext db) : IHealthCheck
{
    /// <summary>The check's name.</summary>
    public const string Name = "audit-append-only";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var canChange = await db.Database.SqlQueryRaw<bool>(AppendOnlyAccess.CanChangeRecordsSql + " AS \"Value\"")
            .SingleAsync(cancellationToken);

        return canChange
            ? HealthCheckResult.Degraded("The API's database role can update, delete or truncate audit records: the log is not append-only.")
            : HealthCheckResult.Healthy("The API's database role can only read and insert audit records.");
    }
}
