using CareBridge.BuildingBlocks.Contracts;
using Insights.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using NpgsqlTypes;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// Writes <c>event_archive</c>: every consumed event once, by its id, in the transaction that projects it.
/// </summary>
internal static class EventArchive
{
    /// <summary>
    /// Archives an event unless an event with the same id is archived already. The insert is what makes the projections
    /// idempotent: the caller projects the event only when it returns <see langword="true"/>, and a concurrent copy of the
    /// same event waits on the primary key until the first commits, then inserts nothing.
    /// </summary>
    /// <param name="database">The database, in the projecting transaction.</param>
    /// <param name="archived">The event, as the Domain sees it.</param>
    /// <param name="integrationEvent">The event, as it arrived.</param>
    /// <param name="archivedAt">The archiving time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns><see langword="true"/> when the event is new.</returns>
    public static async Task<bool> TryAppendAsync(
        DatabaseFacade database,
        ArchivedEvent archived,
        object integrationEvent,
        DateTimeOffset archivedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(archived);
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var descriptor = IntegrationEventDescriptor.For(integrationEvent.GetType());
        var inserted = await database.ExecuteSqlRawAsync(
            """
            INSERT INTO event_archive (event_id, event_type, event_version, occurred_at, case_id, payload, archived_at)
            VALUES (@event_id, @event_type, @event_version, @occurred_at, @case_id, @payload, @archived_at)
            ON CONFLICT (event_id) DO NOTHING
            """,
            [
                new NpgsqlParameter("event_id", NpgsqlDbType.Uuid) { Value = archived.EventId },
                new NpgsqlParameter("event_type", NpgsqlDbType.Text) { Value = descriptor.Type },
                new NpgsqlParameter("event_version", NpgsqlDbType.Integer) { Value = descriptor.Version },
                new NpgsqlParameter("occurred_at", NpgsqlDbType.TimestampTz) { Value = archived.OccurredAt.ToUniversalTime() },
                new NpgsqlParameter("case_id", NpgsqlDbType.Uuid) { Value = archived.CaseId is { } caseId ? caseId : DBNull.Value },
                new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = ConsumedEvents.Serialize(integrationEvent) },
                new NpgsqlParameter("archived_at", NpgsqlDbType.TimestampTz) { Value = archivedAt.ToUniversalTime() },
            ],
            cancellationToken);
        return inserted == 1;
    }
}
