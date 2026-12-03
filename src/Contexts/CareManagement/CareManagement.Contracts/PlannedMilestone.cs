namespace CareManagement.Contracts;

/// <summary>A milestone of an activated care plan (<see cref="CarePlanActivated"/>).</summary>
/// <param name="MilestoneId">The milestone; task and appointment events refer to it.</param>
/// <param name="MilestoneCode">The milestone's code within the template, for example <c>follow-up-call-48h</c>.</param>
/// <param name="Kind">What kind of follow-up it is.</param>
/// <param name="DueOn">The calendar date the milestone falls due (UTC).</param>
public sealed record PlannedMilestone(Guid MilestoneId, string MilestoneCode, MilestoneKind Kind, DateOnly DueOn);
