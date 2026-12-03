using CareBridge.BuildingBlocks.Contracts;

namespace CareManagement.Contracts;

/// <summary>
/// Published when a coordinator skips a milestone that does not apply. The reason is free text and stays in
/// care-management. A skipped milestone is resolved: it is never missed.
/// </summary>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="CarePlanId">The care plan the milestone belongs to.</param>
/// <param name="CaseId">The case.</param>
/// <param name="MilestoneCode">The milestone's code within the template.</param>
/// <param name="SkippedAt">When it was skipped, in UTC.</param>
[IntegrationEvent("carebridge.care-management.milestone-skipped", version: 1)]
public sealed record MilestoneSkipped(Guid MilestoneId, Guid CarePlanId, Guid CaseId, string MilestoneCode, DateTimeOffset SkippedAt) : IIntegrationEvent;
