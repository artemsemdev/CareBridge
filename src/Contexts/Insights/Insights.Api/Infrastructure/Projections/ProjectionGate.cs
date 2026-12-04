using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// The gate between the live consumer and a rebuild's swap: one PostgreSQL transaction-level advisory lock. Every live
/// projection takes it shared, so any number of events are projected at once; the swap takes it exclusive, so it waits
/// for the events being projected to commit and holds back the next ones until the rebuilt tables are in place. Nothing
/// is lost: an event held back is projected into the new tables when the swap commits, and an event that committed while
/// the shadow tables were built is in the archive, from which the swap replays it (<see cref="ProjectionRebuilder"/>).
/// </summary>
/// <remarks>
/// PostgreSQL queues a shared request behind a waiting exclusive one, so a steady stream of events cannot starve the
/// swap; the swap itself is short (the tail, then renames).
/// </remarks>
internal static class ProjectionGate
{
    /// <summary>The advisory lock key: "INSIGHTS" in ASCII, unique within the insights database.</summary>
    public const long Key = 0x494E_5349_4748_5453;

    /// <summary>Takes the gate shared, until the current transaction ends.</summary>
    /// <param name="database">The database, in a transaction.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the gate is held.</returns>
    public static Task EnterSharedAsync(DatabaseFacade database, CancellationToken cancellationToken) =>
        database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared({Key})", cancellationToken);

    /// <summary>Takes the gate exclusive, until the current transaction ends.</summary>
    /// <param name="database">The database, in a transaction.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the gate is held.</returns>
    public static Task EnterExclusiveAsync(DatabaseFacade database, CancellationToken cancellationToken) =>
        database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({Key})", cancellationToken);
}
