using Audit.Api.Features.RecordEvents;
using Audit.Api.Tests.Infrastructure;
using Audit.Domain.Common;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Contracts;

namespace Audit.Integration.Tests.Infrastructure;

/// <summary>
/// Audits events straight into a database as the runtime login, as the consumer does (one transaction per event, the
/// chain's lock held until it commits), without a host: for the tests that need a filled log on a database of their own.
/// </summary>
internal static class ChainWriter
{
    /// <summary>Audits events, one transaction each, in order.</summary>
    /// <param name="database">The database.</param>
    /// <param name="clock">The API's clock (at the database's precision, so the stored record hashes as computed).</param>
    /// <param name="events">The events.</param>
    /// <returns>The appended records.</returns>
    public static async Task<IReadOnlyList<AuditRecord>> AppendAsync(AuditDatabase database, TimeProvider clock, params IIntegrationEvent[] events)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var appender = new AuditAppender(clock);
        var records = new List<AuditRecord>();
        foreach (var integrationEvent in events)
        {
            var metadata = new AuditedMessage(Guid.CreateVersion7(), clock.GetUtcNow(), null);
            var entry = AuditAppender.Read(integrationEvent, metadata) switch
            {
                AuditEntry read => read,
                DomainError error => throw new InvalidOperationException($"The event cannot be audited: {error}."),
            };

            await using var db = database.OpenRuntimeContext();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var outcome = await appender.AppendAsync(db, entry, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            records.Add(outcome.Record ?? throw new InvalidOperationException("A fresh event id was audited before."));
        }

        return records;
    }
}
