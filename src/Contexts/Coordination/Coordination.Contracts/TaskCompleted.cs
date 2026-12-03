using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published when a coordination task is completed. A task created for a missed milestone carries the milestone's id,
/// and care-management completes that milestone when it receives this event (ADR-014, F9: no HTTP lookup).
/// </summary>
/// <remarks>
/// The contract came before its producer (#65). Coordination's task domain (#77) publishes it, in the transaction that
/// completes the task, together with <see cref="TaskStatusChanged"/>.
/// </remarks>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">The case the task belongs to.</param>
/// <param name="CompletedByUserId">
/// The user who completed the task (its assignee): the user id derived from the token's subject
/// (<c>SubjectUserIds.FromSubject</c>), never a name.
/// </param>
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
