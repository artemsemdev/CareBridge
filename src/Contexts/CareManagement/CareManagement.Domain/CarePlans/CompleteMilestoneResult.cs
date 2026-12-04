using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>The milestone was Pending or Due, or Missed for a late completion, and is now Completed.</summary>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="Transition">The milestone's status change.</param>
public sealed record CompletionRecorded(Guid MilestoneId, Transition<MilestoneStatus> Transition);

/// <summary>
/// The milestone was already Completed, so nothing changed and no event was raised. Not an error: a redelivered
/// <c>task-completed</c> or <c>appointment-completed</c> event (#65), or a repeated request, lands here.
/// </summary>
/// <param name="MilestoneId">The milestone.</param>
/// <param name="CompletedBy">What completed it the first time.</param>
/// <param name="CompletedAt">When it was completed the first time.</param>
public sealed record AlreadyCompleted(Guid MilestoneId, MilestoneSource CompletedBy, DateTimeOffset CompletedAt);

/// <summary>
/// The outcome of <see cref="CarePlan.CompleteMilestone"/>: the completion was recorded, the milestone was already
/// completed, or the command was refused. A C# 15 union, so a <c>switch</c> over the three cases is exhaustive.
/// </summary>
public union CompleteMilestoneResult(CompletionRecorded, AlreadyCompleted, DomainError);
