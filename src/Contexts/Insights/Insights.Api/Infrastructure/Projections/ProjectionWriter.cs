using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// Writes one event's <see cref="ProjectionChanges"/> into the projection rows of a context, live or shadow, in the
/// caller's transaction: merges the state rows with the Domain's merges and saves them, then adds the event's count to
/// its <c>alert_stats_daily</c> row.
/// </summary>
/// <remarks>
/// <para>
/// <b>State rows</b> (a case, an alert, a task...) are read by key, merged with the change and written back only when the
/// merge changed them. Two events that change the same row at once are serialized by the row's <c>xmin</c> token: the
/// second <c>SaveChanges</c> fails with a concurrency conflict (or a unique violation, when both insert it), and the
/// handler's retry projects it again on the committed row. Because the merges are order-independent, the retried result
/// is the one a serial order would have given. Such races are rare: they need two events about one entity at once.
/// </para>
/// <para>
/// <b>The daily alert counts</b> are different: every alert event of a day and severity adds to the same row, so a burst
/// of alerts (the missed milestones of a few hundred cases, say) makes it the hottest row of the projections. Read, added
/// to and written back under the <c>xmin</c> token, it lost most of its races under load and ran out of retries (#280).
/// The count is therefore one atomic <c>INSERT ... ON CONFLICT DO UPDATE SET raised = raised + excluded.raised, ...</c>:
/// PostgreSQL adds to the row as it is when the statement runs, and a concurrent writer waits for the row lock instead of
/// failing. It runs last, so the lock is held only until the commit that follows, and the transaction never waits for
/// another row while it holds it. Each event is counted once: the statement runs only for an event the archive took as
/// new, in the same transaction, so a rollback takes the archive row and the count with it.
/// </para>
/// </remarks>
internal static class ProjectionWriter
{
    /// <summary>Writes the changes: merges and saves the state rows, then adds to the day's alert counts.</summary>
    /// <typeparam name="TContext">The live or the shadow context.</typeparam>
    /// <param name="context">The context, in the caller's transaction.</param>
    /// <param name="changes">One event's changes.</param>
    /// <param name="now">The instant of the counts' audit columns.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the rows are written.</returns>
    public static async Task ApplyAsync<TContext>(TContext context, ProjectionChanges changes, DateTimeOffset now, CancellationToken cancellationToken)
        where TContext : DbContext, IProjectionTables
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(changes);

        if (changes.Timeline is { } entry && await context.Timeline.FindAsync([entry.EventId], cancellationToken) is null)
        {
            context.Timeline.Add(entry);
        }

        await MergeAsync(context.Cases, changes.Case, state => [state.CaseId], CaseState.Merge, cancellationToken);
        await MergeAsync(context.Alerts, changes.Alert, state => [state.AlertId], AlertState.Merge, cancellationToken);
        await MergeAsync(context.Tasks, changes.Task, state => [state.TaskId], TaskState.Merge, cancellationToken);
        foreach (var milestone in changes.Milestones)
        {
            await MergeAsync(context.Milestones, milestone, state => [state.MilestoneId], MilestoneState.Merge, cancellationToken);
        }

        await MergeAsync(context.Appointments, changes.Appointment, state => [state.AppointmentId], AppointmentState.Merge, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);

        if (changes.AlertDay is { } counts)
        {
            await AddAlertCountsAsync(context, counts, now, cancellationToken);
        }
    }

    private static async Task AddAlertCountsAsync(DbContext context, AlertDayStats counts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The live table or its shadow twin, as the context maps it.
        var entity = context.Model.FindEntityType(typeof(AlertDayStats))
            ?? throw new InvalidOperationException($"{context.GetType().Name} does not map {nameof(AlertDayStats)}.");
        var table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());

        // The table name comes from the model, never from a request; the values are parameters. No actor in the audit
        // columns: an event has none, as the auditing interceptor finds in a message handler.
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync(
            $"""
            INSERT INTO {table} AS counts (day, severity, raised, acknowledged, escalated, resolved, created_at, updated_at)
            VALUES (@day, @severity, @raised, @acknowledged, @escalated, @resolved, @now, @now)
            ON CONFLICT (day, severity) DO UPDATE SET
                raised = counts.raised + excluded.raised,
                acknowledged = counts.acknowledged + excluded.acknowledged,
                escalated = counts.escalated + excluded.escalated,
                resolved = counts.resolved + excluded.resolved,
                updated_at = excluded.updated_at,
                updated_by = NULL
            """,
            [
                new NpgsqlParameter("day", NpgsqlDbType.Date) { Value = counts.Day },
                new NpgsqlParameter("severity", NpgsqlDbType.Varchar) { Value = counts.Severity.ToString() },
                new NpgsqlParameter("raised", NpgsqlDbType.Integer) { Value = counts.Raised },
                new NpgsqlParameter("acknowledged", NpgsqlDbType.Integer) { Value = counts.Acknowledged },
                new NpgsqlParameter("escalated", NpgsqlDbType.Integer) { Value = counts.Escalated },
                new NpgsqlParameter("resolved", NpgsqlDbType.Integer) { Value = counts.Resolved },
                new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = now.ToUniversalTime() },
            ],
            cancellationToken);
#pragma warning restore EF1002
    }

    private static async Task MergeAsync<TState>(
        DbSet<TState> rows,
        TState? incoming,
        Func<TState, object[]> keyOf,
        Func<TState, TState, TState> merge,
        CancellationToken cancellationToken)
        where TState : class
    {
        if (incoming is null)
        {
            return;
        }

        var current = await rows.FindAsync(keyOf(incoming), cancellationToken);
        if (current is null)
        {
            rows.Add(incoming);
            return;
        }

        var merged = merge(current, incoming);
        if (!merged.Equals(current))
        {
            rows.Entry(current).CurrentValues.SetValues(merged);
        }
    }
}
