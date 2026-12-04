using CareBridge.BuildingBlocks.Contracts;

namespace Coordination.Contracts;

/// <summary>
/// Published on every change of a coordination task's status: started, completed, deferred, reopened or canceled. A
/// completion also publishes <see cref="TaskCompleted"/>, which carries what care-management needs.
/// </summary>
/// <param name="TaskId">The task.</param>
/// <param name="CaseId">The case the task belongs to.</param>
/// <param name="Status">The status after the change.</param>
/// <param name="PreviousStatus">The status before the change.</param>
/// <param name="ChangedAt">When it changed, in UTC.</param>
[IntegrationEvent("carebridge.coordination.task-status-changed", version: 1)]
public sealed record TaskStatusChanged(
    Guid TaskId,
    Guid CaseId,
    CareTaskStatus Status,
    CareTaskStatus PreviousStatus,
    DateTimeOffset ChangedAt) : IIntegrationEvent;
