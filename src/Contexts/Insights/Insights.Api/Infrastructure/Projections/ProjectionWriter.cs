using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// Merges one event's <see cref="ProjectionChanges"/> into the projection rows of a context, live or shadow, with the
/// Domain's merges: the row is read by key, merged with the change and written back only when the merge changed it.
/// The caller saves.
/// </summary>
/// <remarks>
/// Two events that change the same row at once are serialized by the row's <c>xmin</c> token: the second
/// <c>SaveChanges</c> fails with a concurrency conflict (or a unique violation, when both insert it), and the handler's
/// retry projects it again on the committed row. Because the merges are order-independent, the retried result is the
/// one a serial order would have given.
/// </remarks>
internal static class ProjectionWriter
{
    /// <summary>Merges the changes into the tracked rows.</summary>
    /// <param name="tables">The projection tables.</param>
    /// <param name="changes">One event's changes.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the rows are merged.</returns>
    public static async Task ApplyAsync(IProjectionTables tables, ProjectionChanges changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(changes);

        if (changes.Timeline is { } entry && await tables.Timeline.FindAsync([entry.EventId], cancellationToken) is null)
        {
            tables.Timeline.Add(entry);
        }

        await MergeAsync(tables.Cases, changes.Case, state => [state.CaseId], CaseState.Merge, cancellationToken);
        await MergeAsync(tables.Alerts, changes.Alert, state => [state.AlertId], AlertState.Merge, cancellationToken);
        await MergeAsync(tables.Tasks, changes.Task, state => [state.TaskId], TaskState.Merge, cancellationToken);
        foreach (var milestone in changes.Milestones)
        {
            await MergeAsync(tables.Milestones, milestone, state => [state.MilestoneId], MilestoneState.Merge, cancellationToken);
        }

        await MergeAsync(tables.Appointments, changes.Appointment, state => [state.AppointmentId], AppointmentState.Merge, cancellationToken);
        await MergeAsync(tables.AlertDays, changes.AlertDay, stats => [stats.Day, stats.Severity], AlertDayStats.Merge, cancellationToken);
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
