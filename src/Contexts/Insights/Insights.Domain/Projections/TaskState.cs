using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// What insights knows about one care task (table <c>task_state</c>): its current status, assignee, priority and due date,
/// from coordination's task events. The workload, the overdue count and the SLA compliance are computed from these rows
/// at query time, because whether a task is overdue depends on the clock, not on an event.
/// </summary>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">Its case.</param>
/// <param name="TaskTypeCode">Its type, from <c>task-created</c>.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="AlertId">The alert it follows up, if any.</param>
/// <param name="MilestoneId">The milestone it follows up, if any.</param>
/// <param name="Priority">The latest priority.</param>
/// <param name="DueAt">The latest due date (the SLA).</param>
/// <param name="TermsSetAt">When <paramref name="Priority"/> and <paramref name="DueAt"/> were set.</param>
/// <param name="AssigneeUserId">The latest assignee's user id; <see langword="null"/> while unassigned.</param>
/// <param name="AssignedAt">When <paramref name="AssigneeUserId"/> was set.</param>
/// <param name="Status">The latest status.</param>
/// <param name="StatusChangedAt">When <paramref name="Status"/> was set.</param>
/// <param name="CompletedAt">The latest completion.</param>
public sealed record TaskState(
    Guid TaskId,
    Guid CaseId,
    string? TaskTypeCode,
    DateTimeOffset? CreatedAt,
    Guid? AlertId,
    Guid? MilestoneId,
    TaskPriority? Priority,
    DateTimeOffset? DueAt,
    DateTimeOffset? TermsSetAt,
    Guid? AssigneeUserId,
    DateTimeOffset? AssignedAt,
    CareTaskStatus? Status,
    DateTimeOffset? StatusChangedAt,
    DateTimeOffset? CompletedAt)
{
    /// <summary>The statuses of a task that still needs work, as coordination's work queue counts them.</summary>
    public static IReadOnlyList<CareTaskStatus> OpenStatuses { get; } = [CareTaskStatus.Open, CareTaskStatus.InProgress, CareTaskStatus.Deferred];

    /// <summary>Gets a value indicating whether the task still needs work.</summary>
    public bool IsOpen => Status is { } status && OpenStatuses.Contains(status);

    /// <summary>Returns whether the task is open and past its due date at <paramref name="asOf"/>.</summary>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns><see langword="true"/> when the task is overdue.</returns>
    public bool IsOverdueAt(DateTimeOffset asOf) => IsOpen && DueAt < asOf;

    /// <summary>
    /// Returns whether a completed task met its SLA: completed by its due date. <see langword="null"/> when the task is not
    /// completed or its due date is not known yet.
    /// </summary>
    public bool? CompletedOnTime => Status == CareTaskStatus.Completed && CompletedAt is { } completed && DueAt is { } due ? completed <= due : null;

    /// <summary>Merges two partial states of the same task (a join: commutative, associative and idempotent).</summary>
    /// <param name="left">One state.</param>
    /// <param name="right">The other.</param>
    /// <returns>The merged state.</returns>
    public static TaskState Merge(TaskState left, TaskState right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var terms = LatestTerms(left, right);
        var assignment = LatestAssignment(left, right);
        var status = Join.LastWriterWins((left.Status, left.StatusChangedAt), (right.Status, right.StatusChangedAt));
        return new TaskState(
            left.TaskId,
            Join.Known<Guid>(left.CaseId, right.CaseId) ?? left.CaseId,
            Join.Known(left.TaskTypeCode, right.TaskTypeCode),
            Join.Earliest(left.CreatedAt, right.CreatedAt),
            Join.Known(left.AlertId, right.AlertId),
            Join.Known(left.MilestoneId, right.MilestoneId),
            terms.Priority,
            terms.DueAt,
            terms.TermsSetAt,
            assignment.AssigneeUserId,
            assignment.AssignedAt,
            status.Value,
            status.At,
            Join.Latest(left.CompletedAt, right.CompletedAt));
    }

    // Priority and due date travel together (task-created, task-assigned): the later pair wins; at the same instant the
    // higher priority, then the later due date.
    private static TaskState LatestTerms(TaskState left, TaskState right)
    {
        if (left.TermsSetAt is not { } leftAt)
        {
            return right.TermsSetAt is null ? left : right;
        }

        if (right.TermsSetAt is not { } rightAt)
        {
            return left;
        }

        var order = leftAt.CompareTo(rightAt);
        if (order == 0)
        {
            order = Comparer<TaskPriority?>.Default.Compare(left.Priority, right.Priority);
        }

        if (order == 0)
        {
            order = Comparer<DateTimeOffset?>.Default.Compare(left.DueAt, right.DueAt);
        }

        return order >= 0 ? left : right;
    }

    // The later assignment wins; at the same instant the greater user id.
    private static TaskState LatestAssignment(TaskState left, TaskState right)
    {
        if (left.AssignedAt is not { } leftAt)
        {
            return right.AssignedAt is null ? left : right;
        }

        if (right.AssignedAt is not { } rightAt)
        {
            return left;
        }

        var order = leftAt.CompareTo(rightAt);
        return order > 0 || (order == 0 && Comparer<Guid?>.Default.Compare(left.AssigneeUserId, right.AssigneeUserId) >= 0) ? left : right;
    }
}
