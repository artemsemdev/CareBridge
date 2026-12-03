using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Data.Conventions;
using Coordination.Api.Features.Shared;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Domain.CareTasks;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Features.ListTasks;

/// <summary>
/// Reads one page of tasks with keyset pagination in work-queue order: the due date ascending, then the priority rank
/// descending (the generated column <c>priority_rank</c>), then the id ascending, which the index
/// <c>ix_care_tasks_queue</c> serves. The cursor holds the last item's due date, rank and id, so the next page starts right
/// after it without an offset. The filters are not part of the cursor: a client that changes them starts again from the
/// first page.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
/// <param name="clock">The clock: what overdue means now.</param>
internal sealed class ListTasksHandler(CoordinationDbContext db, CursorPaginator paginator, TimeProvider clock)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "coordination.tasks";

    public async Task<PagedResponse<TaskResponse>> HandleAsync(
        TaskListFilter filter,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<TaskCursor>(cursor, pageSize, CursorScope);
        var now = clock.GetUtcNow();

        var tasks = db.Tasks.AsQueryable();
        if (filter.AssigneeId is { } assigneeId)
        {
            tasks = tasks.Where(task => task.AssigneeId == assigneeId);
        }

        if (filter.Unassigned is { } unassigned)
        {
            tasks = unassigned
                ? tasks.Where(task => task.AssigneeId == null)
                : tasks.Where(task => task.AssigneeId != null);
        }

        if (filter.Statuses.Count > 0)
        {
            var statuses = filter.Statuses;
            tasks = tasks.Where(task => statuses.Contains(task.Status));
        }

        if (filter.Types.Count > 0)
        {
            var types = filter.Types;
            tasks = tasks.Where(task => types.Contains(task.Type));
        }

        if (filter.Priorities.Count > 0)
        {
            var priorities = filter.Priorities;
            tasks = tasks.Where(task => priorities.Contains(task.Priority));
        }

        if (filter.CaseId is { } caseId)
        {
            tasks = tasks.Where(task => task.CaseId == caseId);
        }

        if (filter.DueBefore is { } dueBefore)
        {
            var before = dueBefore.ToUniversalTime();
            tasks = tasks.Where(task => task.DueAt < before);
        }

        if (filter.Overdue is { } overdue)
        {
            // CareTask.IsOverdue, in SQL: not closed and past the due date.
            tasks = overdue
                ? tasks.Where(task => task.Status != CareTaskStatus.Completed && task.Status != CareTaskStatus.Canceled && task.DueAt < now)
                : tasks.Where(task => task.Status == CareTaskStatus.Completed || task.Status == CareTaskStatus.Canceled || task.DueAt >= now);
        }

        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC. PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var at = after.DueAt.ToUniversalTime();
            var rank = after.PriorityRank;
            var id = after.Id;
            tasks = tasks.Where(task =>
                task.DueAt > at
                || (task.DueAt == at
                    && (EF.Property<int>(task, CareTaskConfiguration.PriorityRankProperty) < rank
                        || (EF.Property<int>(task, CareTaskConfiguration.PriorityRankProperty) == rank && task.Id.CompareTo(id) > 0))));
        }

        // The version (xmin) is a shadow property: read it with the row instead of tracking every task of the page.
        var rows = await tasks
            .AsNoTracking()
            .OrderBy(task => task.DueAt)
            .ThenByDescending(task => EF.Property<int>(task, CareTaskConfiguration.PriorityRankProperty))
            .ThenBy(task => task.Id)
            .Take(page.FetchSize)
            .Select(task => new { Task = task, Version = EF.Property<uint>(task, ConcurrencyToken.PropertyName) })
            .ToListAsync(cancellationToken);

        return paginator.ToPage(
            rows.ConvertAll(row => TaskResponse.From(row.Task, row.Version, now)),
            page,
            item => new TaskCursor(item.DueAt, (int)item.Priority, item.Id));
    }
}

/// <summary>The keyset of the work-queue order: the last item's due date, priority rank and id.</summary>
/// <param name="DueAt">When the item is due.</param>
/// <param name="PriorityRank">The item's priority, from 0 (low) to 3 (urgent).</param>
/// <param name="Id">The item's id.</param>
internal sealed record TaskCursor(DateTimeOffset DueAt, int PriorityRank, Guid Id);
