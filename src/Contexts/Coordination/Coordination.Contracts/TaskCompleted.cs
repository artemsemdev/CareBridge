using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published when a coordination task is completed. A task created for a missed milestone carries the milestone's id,
/// and care-management completes that milestone when it receives this event (ADR-014, F9: no HTTP lookup).
/// </summary>
/// <remarks>
/// The contract comes before its producer: coordination's task domain (#77) publishes it. Until then care-management
/// already consumes it, and its schema in contracts/events/ is checked like every other contract.
/// </remarks>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">The case the task belongs to.</param>
/// <param name="CompletedByUserId">The user who completed the task (the token's subject), never a name.</param>
/// <param name="CompletedAt">When the task was completed, in UTC.</param>
/// <param name="AlertId">The monitoring alert the task was created for, if any.</param>
/// <param name="MilestoneId">The care-management milestone the task satisfies, if any.</param>
[IntegrationEvent("carebridge.coordination.task-completed", version: 1)]
public sealed record TaskCompleted(
    Guid TaskId,
    Guid CaseId,
    Guid CompletedByUserId,
    DateTimeOffset CompletedAt,
    Guid? AlertId = null,
    Guid? MilestoneId = null) : IIntegrationEvent;
