using System.Data;
using System.Diagnostics;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Telemetry;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// Rebuilds every projection from the event archive, without stopping the live consumer and without losing an event.
/// </summary>
/// <remarks>
/// <list type="number">
///   <item><b>Replay.</b> Reads the archive in one snapshot, in (occurred_at, event_id) order, into an in-memory
///   <see cref="ProjectionState"/>, the same merges the live consumer applies, and remembers which archive positions it
///   saw.</item>
///   <item><b>Shadow.</b> Creates the projection tables in the shadow schema <c>insights_rebuild</c> from the same model as
///   the live ones and bulk-inserts the replayed rows. The live consumer goes on projecting into <c>public</c>
///   meanwhile.</item>
///   <item><b>Swap</b>, one transaction: takes the <see cref="ProjectionGate"/> exclusive, which waits for the events being
///   projected to commit and holds back new ones; projects the tail (the archive rows the snapshot did not see: positions
///   after the last one it saw, and the gaps below it, which a transaction that had not committed yet left) into the
///   shadow tables; moves the live tables to <c>insights_retired</c> and the shadow tables into <c>public</c>; drops the
///   old ones; logs the run in <c>projection_rebuilds</c>. The events held back are projected into the new tables when it
///   commits.</item>
/// </list>
/// The replay holds the projections in memory: sized for the demo's and a pilot's volumes, not for years of events.
/// </remarks>
/// <param name="clock">The clock of the rebuild log and the audit columns.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ProjectionRebuilder(TimeProvider clock, ILogger<ProjectionRebuilder> logger)
{
    /// <summary>The schema the swap moves the old tables to, and drops.</summary>
    public const string RetiredSchema = "insights_retired";

    /// <summary>The rows inserted per round trip when the shadow tables are filled.</summary>
    public const int BatchSize = 1_000;

    /// <summary>Gets or sets a hook the tests use to project live events between the shadow build and the swap.</summary>
    internal Func<CancellationToken, Task>? BeforeSwap { get; set; }

    /// <summary>Rebuilds the projections.</summary>
    /// <param name="db">The live context.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The run, as logged in <c>projection_rebuilds</c>.</returns>
    public async Task<ProjectionRebuildRecord> RebuildAsync(InsightsDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        using var activity = InsightsTelemetry.ActivitySource.StartActivity("RebuildProjections");
        var startedAt = clock.GetUtcNow();
        var strategy = db.Database.CreateExecutionStrategy();

        var checksumBefore = await strategy.ExecuteAsync(
            db,
            async (context, token) => await InTransactionAsync(context.Database, IsolationLevel.ReadCommitted, database => ProjectionChecksum.ComputeAsync(database, "public", token), token),
            cancellationToken);

        var (state, seen) = await strategy.ExecuteAsync(db, (context, token) => ReplayAsync(context, token), cancellationToken);
        LogReplayed(logger, state.AppliedEvents);

        await strategy.ExecuteAsync(db, (context, token) => BuildShadowAsync(context, state, token), cancellationToken);

        if (BeforeSwap is { } beforeSwap)
        {
            await beforeSwap(cancellationToken);
        }

        var run = await strategy.ExecuteAsync(
            db,
            (context, token) => SwapAsync(context, seen, state.AppliedEvents, startedAt, checksumBefore.Checksum, token),
            cancellationToken);

        activity?.SetTag("carebridge.rebuild.events", run.ReplayedEvents);
        LogRebuilt(logger, run.ProjectionVersion, run.ReplayedEvents, run.TailEvents, run.ChecksumBefore, run.ChecksumAfter);
        return run;
    }

    /// <summary>Returns the latest rebuild, or <see langword="null"/> when the projections were never rebuilt.</summary>
    /// <param name="db">The live context.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The run.</returns>
    public static Task<ProjectionRebuildRecord?> LatestAsync(InsightsDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.ProjectionRebuilds.AsNoTracking().OrderByDescending(run => run.CompletedAt).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Reads an archived event back into the Domain's event.</summary>
    /// <param name="record">The archive row.</param>
    /// <returns>The event.</returns>
    public static ArchivedEvent ToArchivedEvent(ArchivedEventRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var integrationEvent = ConsumedEvents.Deserialize(record.EventType, record.EventVersion, record.Payload);
        return new ArchivedEvent(record.EventId, ContractMapper.ToDomain(integrationEvent));
    }

    private static async Task<T> InTransactionAsync<T>(DatabaseFacade database, IsolationLevel isolation, Func<DatabaseFacade, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await database.BeginTransactionAsync(isolation, cancellationToken);
        var result = await work(database);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static async Task<(ProjectionState State, HashSet<long> Seen)> ReplayAsync(InsightsDbContext db, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var state = new ProjectionState();
        var seen = new HashSet<long>();

        // One snapshot for the whole read; read-only, so it never blocks or fails the live consumer.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var archive = db.EventArchive.AsNoTracking()
            .OrderBy(record => record.OccurredAt)
            .ThenBy(record => record.EventId)
            .AsAsyncEnumerable();
        await foreach (var record in archive.WithCancellation(cancellationToken))
        {
            seen.Add(record.Position);
            state.Apply(ToArchivedEvent(record));
        }

        await transaction.CommitAsync(cancellationToken);
        return (state, seen);
    }

    private async Task<bool> BuildShadowAsync(InsightsDbContext db, ProjectionState state, CancellationToken cancellationToken)
    {
        // A failed run may have left either schema behind.
        await db.Database.ExecuteSqlRawAsync(
            $"DROP SCHEMA IF EXISTS {ShadowProjectionDbContext.Schema} CASCADE; DROP SCHEMA IF EXISTS {RetiredSchema} CASCADE",
            cancellationToken);

        await using var shadow = ShadowProjectionDbContext.Create(db.Database.GetDbConnection(), clock);
        await shadow.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(cancellationToken);

        await InsertAsync(shadow, shadow.Timeline, state.Timeline.Values, cancellationToken);
        await InsertAsync(shadow, shadow.Cases, state.Cases.Values, cancellationToken);
        await InsertAsync(shadow, shadow.Alerts, state.Alerts.Values, cancellationToken);
        await InsertAsync(shadow, shadow.Tasks, state.Tasks.Values, cancellationToken);
        await InsertAsync(shadow, shadow.Milestones, state.Milestones.Values, cancellationToken);
        await InsertAsync(shadow, shadow.Appointments, state.Appointments.Values, cancellationToken);
        await InsertAsync(shadow, shadow.AlertDays, state.AlertDays.Values, cancellationToken);
        return true;
    }

    private static async Task InsertAsync<TRow>(DbContext shadow, DbSet<TRow> rows, IEnumerable<TRow> values, CancellationToken cancellationToken)
        where TRow : class
    {
        foreach (var batch in values.Chunk(BatchSize))
        {
            rows.AddRange(batch);
            await shadow.SaveChangesAsync(cancellationToken);
            shadow.ChangeTracker.Clear();
        }
    }

    private async Task<ProjectionRebuildRecord> SwapAsync(
        InsightsDbContext db,
        HashSet<long> seen,
        long replayed,
        DateTimeOffset startedAt,
        string checksumBefore,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await ProjectionGate.EnterExclusiveAsync(db.Database, cancellationToken);

        // The tail: what committed after the replay's snapshot. With the gate held no event is being archived, so this is
        // everything the shadow tables lack.
        var last = seen.Count == 0 ? 0 : seen.Max();
        long[] gaps = [.. Enumerable.Range(1, checked((int)last)).Select(position => (long)position).Where(position => !seen.Contains(position))];
        var tail = await db.EventArchive
            .FromSqlRaw(
                "SELECT * FROM event_archive WHERE position > @last OR position = ANY(@gaps)",
                new NpgsqlParameter("last", NpgsqlDbType.Bigint) { Value = last },
                new NpgsqlParameter("gaps", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = gaps })
            .AsNoTracking()
            .OrderBy(record => record.OccurredAt)
            .ThenBy(record => record.EventId)
            .ToListAsync(cancellationToken);

        await using (var shadow = ShadowProjectionDbContext.Create(db.Database.GetDbConnection(), clock))
        {
            await shadow.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken);
            foreach (var record in tail)
            {
                await ProjectionWriter.ApplyAsync(shadow, Projector.Project(ToArchivedEvent(record)), cancellationToken);
                await shadow.SaveChangesAsync(cancellationToken);
            }
        }

        var swap = string.Join(
            '\n',
            ProjectionModel.Tables.Select(table =>
                $"ALTER TABLE public.{table} SET SCHEMA {RetiredSchema}; ALTER TABLE {ShadowProjectionDbContext.Schema}.{table} SET SCHEMA public;"));
        // Identifiers from fixed lists, never from a request.
#pragma warning disable EF1002
        await db.Database.ExecuteSqlRawAsync(
            $"CREATE SCHEMA {RetiredSchema};\n{swap}\nDROP SCHEMA {RetiredSchema} CASCADE; DROP SCHEMA {ShadowProjectionDbContext.Schema} CASCADE;",
            cancellationToken);
#pragma warning restore EF1002

        var (checksumAfter, _) = await ProjectionChecksum.ComputeAsync(db.Database, "public", cancellationToken);
        var run = new ProjectionRebuildRecord(
            Guid.CreateVersion7(),
            ProjectionVersion.Current,
            startedAt,
            clock.GetUtcNow(),
            replayed + tail.Count,
            tail.Count,
            checksumBefore,
            checksumAfter);
        db.ProjectionRebuilds.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return run;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Replayed {Events} archived events into memory.")]
    private static partial void LogReplayed(ILogger logger, int events);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Rebuilt the projections (version {Version}) from {Events} archived events, {Tail} of them archived during the rebuild; checksum {Before} before, {After} after.")]
    private static partial void LogRebuilt(ILogger logger, int version, long events, long tail, string before, string after);
}
