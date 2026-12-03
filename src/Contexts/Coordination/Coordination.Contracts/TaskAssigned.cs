using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published when a coordination task gets a new assignee: assigned, reassigned, or taken by the coordinator who started
/// it. It carries the priority and due date so that a consumer such as notifications can tell the assignee without a
/// lookup.
/// </summary>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">The case the task belongs to.</param>
/// <param name="AssigneeUserId">
/// The new assignee: the user id derived from the token's subject (<c>SubjectUserIds.FromSubject</c>), never a name.
/// </param>
/// <param name="Priority">How urgent the task is.</param>
/// <param name="DueAt">When the task is due, in UTC.</param>
/// <param name="AssignedAt">When it was assigned, in UTC.</param>
/// <param name="PreviousAssigneeUserId">The previous assignee's user id, if the task had one.</param>
[IntegrationEvent("carebridge.coordination.task-assigned", version: 1)]
public sealed record TaskAssigned(
    Guid TaskId,
    Guid CaseId,
    Guid AssigneeUserId,
    TaskPriority Priority,
    DateTimeOffset DueAt,
    DateTimeOffset AssignedAt,
    Guid? PreviousAssigneeUserId = null) : IIntegrationEvent;
