using CareBridge.BuildingBlocks.Contracts;

namespace CareManagement.Contracts;

/// <summary>
/// Published by the milestone scheduler when a due milestone was neither completed nor skipped within the grace
/// period. Monitoring raises a missed-milestone alert from it.
/// </summary>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="CarePlanId">The care plan the milestone belongs to.</param>
/// <param name="CaseId">The case.</param>
/// <param name="MilestoneCode">The milestone's code within the template.</param>
/// <param name="DueOn">The calendar date the milestone was due (UTC).</param>
/// <param name="MissedAt">When the scheduler marked it missed, in UTC.</param>
[IntegrationEvent("carebridge.care-management.milestone-missed", version: 1)]
public sealed record MilestoneMissed(Guid MilestoneId, Guid CarePlanId, Guid CaseId, string MilestoneCode, DateOnly DueOn, DateTimeOffset MissedAt)
    : IIntegrationEvent;
