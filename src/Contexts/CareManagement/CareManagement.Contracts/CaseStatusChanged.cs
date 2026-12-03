using CareBridge.BuildingBlocks.Contracts;

namespace CareManagement.Contracts;

/// <summary>
/// Published on every case status change: Open to Active at intake, then the coordinators' transitions (on hold,
/// resumed, closed, readmitted). Closing or readmitting a case cancels its care plan in the same transaction, so this
/// event is also how consumers learn that the plan's open milestones no longer apply.
/// </summary>
/// <remarks>
/// The hold reason (free text) and the closure outcome are not published: no consumer needs them. A consumer that does
/// later gets the outcome as an optional property, an additive change.
/// </remarks>
/// <param name="CaseId">The case.</param>
/// <param name="Status">The status the case moved to.</param>
/// <param name="PreviousStatus">The status the case left.</param>
/// <param name="ChangedAt">When the status changed, in UTC.</param>
[IntegrationEvent("carebridge.care-management.case-status-changed", version: 1)]
public sealed record CaseStatusChanged(Guid CaseId, CaseStatus Status, CaseStatus PreviousStatus, DateTimeOffset ChangedAt) : IIntegrationEvent;
