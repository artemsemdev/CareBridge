using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using Coordination.Domain.CareTasks;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// A task as the API returns it: from the list, <c>GET /api/v1/tasks/{id}</c>, creation, the lifecycle commands and
/// assignment. The <c>etag</c> is the task's version, the same value as the <c>ETag</c> header of <c>GET</c>, so a client
/// can act on a task straight from the list.
/// </summary>
/// <param name="Id">The task id.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="Type">Why it exists.</param>
/// <param name="Title">A short title.</param>
/// <param name="Description">What to do.</param>
/// <param name="Priority">How urgent it is.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="AlertId">The alert it follows up.</param>
/// <param name="MilestoneId">The milestone it satisfies.</param>
/// <param name="AssigneeId">Who works on it.</param>
/// <param name="AssignedAt">When the assignee got it.</param>
/// <param name="DueAt">When it is due.</param>
/// <param name="Overdue">Whether it is overdue.</param>
/// <param name="OpenedAt">When it was created.</param>
/// <param name="StartedAt">When it was last started.</param>
/// <param name="DeferredAt">When it was last deferred.</param>
/// <param name="CompletedAt">When it was completed.</param>
/// <param name="CompletedBy">Who completed it.</param>
/// <param name="CanceledAt">When it was canceled.</param>
/// <param name="CanceledBy">Who canceled it.</param>
/// <param name="Etag">The task's version.</param>
internal sealed record TaskResponse(
    Guid Id,
    Guid CaseId,
    [property: Description("Why the task exists: alertFollowUp (a threshold or trend alert), missedMilestoneFollowUp or manual.")]
    TaskType Type,
    [property: Description("A short title for the queue.")]
    string Title,
    [property: Description("What to do; may be empty.")]
    string Description,
    [property: Description("How urgent the task is: low, medium, high or urgent.")]
    TaskPriority Priority,
    [property: Description("Where the task stands: open, inProgress, completed, deferred or canceled.")]
    CareTaskStatus Status,
    [property: Description("The monitoring alert the task follows up; null for a manual task.")]
    Guid? AlertId,
    [property: Description("The care-plan milestone the task satisfies: the missed milestone of a missedMilestoneFollowUp task. Completing the task reports it to care management.")]
    Guid? MilestoneId,
    [property: Description("The subject of the user the task is assigned to; null while nobody is.")]
    string? AssigneeId,
    [property: Description("When the current assignee got the task, in UTC.")]
    DateTimeOffset? AssignedAt,
    [property: Description("When the task is due, in UTC: its SLA, or the date its creator chose.")]
    DateTimeOffset DueAt,
    [property: Description("Whether the task is overdue now: not completed or canceled, and past dueAt.")]
    bool Overdue,
    [property: Description("When the task was created, in UTC.")]
    DateTimeOffset OpenedAt,
    [property: Description("When the task was last started, in UTC.")]
    DateTimeOffset? StartedAt,
    [property: Description("When the task was last deferred, in UTC.")]
    DateTimeOffset? DeferredAt,
    [property: Description("When the task was completed, in UTC.")]
    DateTimeOffset? CompletedAt,
    [property: Description("The subject of the user who completed it: its assignee.")]
    string? CompletedBy,
    [property: Description("When the task was canceled, in UTC.")]
    DateTimeOffset? CanceledAt,
    [property: Description("The subject of the user who canceled it.")]
    string? CanceledBy,
    [property: Description("The task's version, the same value as the ETag header: send it in If-Match to change the task.")]
    string Etag)
{
    /// <summary>Maps a task and its version.</summary>
    /// <param name="task">The task.</param>
    /// <param name="version">The version of its row (<c>xmin</c>).</param>
    /// <param name="now">The current time, for <see cref="Overdue"/>.</param>
    /// <returns>The representation.</returns>
    public static TaskResponse From(CareTask task, uint version, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(task);

        return new TaskResponse(
            task.Id,
            task.CaseId,
            task.Type,
            task.Title,
            task.Description,
            task.Priority,
            task.Status,
            task.AlertId,
            task.MilestoneId,
            task.AssigneeId,
            task.AssignedAt,
            task.DueAt,
            task.IsOverdue(now),
            task.OpenedAt,
            task.StartedAt,
            task.DeferredAt,
            task.CompletedAt,
            task.CompletedBy,
            task.CanceledAt,
            task.CanceledBy,
            EntityTags.FromVersion(version));
    }
}
