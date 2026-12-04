using System.Globalization;
using System.Text.Json;
using Audit.Api.Infrastructure.Persistence;
using Audit.Domain.Chain;
using Audit.Domain.Common;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace Audit.Api.Features.RecordEvents;

/// <summary>Where an event came from, as its envelope says: the id, the time and the producer's trace.</summary>
/// <param name="EventId">The event id: the message id, the inbox key and the record's unique event id.</param>
/// <param name="OccurredAt">When the event occurred (CloudEvents <c>time</c>).</param>
/// <param name="TraceParent">The producer's W3C <c>traceparent</c>, if any.</param>
public sealed record AuditedMessage(Guid EventId, DateTimeOffset OccurredAt, string? TraceParent)
{
    /// <summary>
    /// Reads the metadata of a received envelope: its id; the CloudEvents <c>time</c> the producer's outbox stamped
    /// (<see cref="CloudEventProperties.Time"/>), else the envelope's sent time, else now; its <c>parent-id</c>.
    /// </summary>
    /// <param name="envelope">The envelope.</param>
    /// <param name="clock">The clock, for a message that carries no time at all.</param>
    /// <returns>The metadata.</returns>
    public static AuditedMessage From(Envelope envelope, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(clock);

        var occurredAt = envelope.Headers.TryGetValue(CloudEventProperties.Time, out var time)
            && DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var stamped)
                ? stamped
                : envelope.SentAt != default ? envelope.SentAt : clock.GetUtcNow();
        return new AuditedMessage(envelope.Id, occurredAt, envelope.ParentId);
    }
}

/// <summary>The outcome of <see cref="AuditAppender.AppendAsync"/>.</summary>
/// <param name="Record">The appended record, or <see langword="null"/> when the event was audited before.</param>
public sealed record AppendOutcome(AuditRecord? Record)
{
    /// <summary>Gets a value indicating whether the event was audited before, so nothing was appended.</summary>
    public bool WasDuplicate => Record is null;
}

/// <summary>
/// Appends audit records to the hash chain, one at a time across every consumer and every API replica: inside the
/// caller's transaction it takes a transaction-level advisory lock on the chain, skips an event that is already in the
/// log, reads the chain's head and adds the next record. The lock is released when the transaction commits or rolls
/// back, so the next append reads a head that includes this record (docs/architecture/audit-log.md, section 3).
/// </summary>
/// <remarks>
/// The unique indexes on the sequence number and the event id are the last line of defense: should two appends ever
/// race without the lock, the second fails instead of forking the chain or auditing an event twice.
/// </remarks>
/// <param name="clock">The clock, at the database's precision: the record's time and id.</param>
public sealed class AuditAppender(TimeProvider clock)
{
    /// <summary>
    /// The key of the chain's advisory lock (<c>pg_advisory_xact_lock</c>), scoped to the audit database. Any constant
    /// works as long as every appender uses the same one; this one spells "AuditLog".
    /// </summary>
    public const long ChainLockKey = 0x41756469744C6F67;

    /// <summary>Reads the audit entry of a received integration event: its contract JSON and envelope metadata.</summary>
    /// <param name="message">The event.</param>
    /// <param name="metadata">The envelope metadata.</param>
    /// <returns>The entry, or why the event cannot be audited.</returns>
    public static Result<AuditEntry> Read(IIntegrationEvent message, AuditedMessage metadata)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(metadata);

        var descriptor = IntegrationEventDescriptor.For(message.GetType());
        var json = JsonSerializer.Serialize(message, message.GetType(), IntegrationEventJson.Options);
        return AuditEntry.FromEvent(metadata.EventId, descriptor.Type, descriptor.Version, metadata.OccurredAt, metadata.TraceParent, json);
    }

    /// <summary>
    /// Appends an entry to the chain in the caller's open transaction, unless its event is already in the log. The record
    /// is added to <paramref name="db"/>; the caller saves and commits (in a message handler, Wolverine's transactional
    /// middleware does, together with the inbox).
    /// </summary>
    /// <param name="db">The context, with an open transaction.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="InvalidOperationException">No transaction is open: the lock would not be held until the commit.</exception>
    public async Task<AppendOutcome> AppendAsync(AuditDbContext db, AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(entry);
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "An audit record must be appended inside a transaction, which holds the chain's lock until it commits.");
        }

        // Serializes appends: blocks until every other appending transaction has committed or rolled back.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({ChainLockKey})", cancellationToken);

        // Idempotent by event id: a copy of an audited event (a republication with the same id that the inbox did not
        // see, or a replay) appends nothing.
        if (await db.AuditRecords.AnyAsync(record => record.EventId == entry.EventId, cancellationToken))
        {
            return new AppendOutcome(null);
        }

        var head = await db.AuditRecords
            .AsNoTracking()
            .OrderByDescending(record => record.Sequence)
            .Select(record => new ChainHead(record.Sequence, record.Hash))
            .FirstOrDefaultAsync(cancellationToken);

        var now = clock.GetUtcNow();
        var record = AuditRecord.Append(entry, head ?? ChainHead.Genesis, Guid.CreateVersion7(now), now);
        db.AuditRecords.Add(record);
        return new AppendOutcome(record);
    }
}
