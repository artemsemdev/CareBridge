using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published when a coordination task is created: the follow-up of a monitoring alert, or a task a coordinator created.
/// It carries identifiers, a type code, the priority and instants only: the title and description stay in coordination.
/// </summary>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">The case the task belongs to.</param>
/// <param name="TaskTypeCode">Why the task exists: <c>alert-follow-up</c>, <c>missed-milestone-follow-up</c> or <c>manual</c>.</param>
/// <param name="Priority">How urgent the task is.</param>
/// <param name="DueAt">When the task is due (its SLA), in UTC. Every task has one.</param>
/// <param name="CreatedAt">When the task was created, in UTC.</param>
/// <param name="AlertId">The monitoring alert the task was created for, if any.</param>
/// <param name="MilestoneId">The care-management milestone the task satisfies, if any: copied from a missed-milestone alert.</param>
[IntegrationEvent("carebridge.coordination.task-created", version: 1)]
public sealed record TaskCreated(
    Guid TaskId,
    Guid CaseId,
    string TaskTypeCode,
    TaskPriority Priority,
    DateTimeOffset DueAt,
    DateTimeOffset CreatedAt,
    Guid? AlertId = null,
    Guid? MilestoneId = null) : IIntegrationEvent;
