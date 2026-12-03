using CareManagement.Domain.CarePlans;

namespace CareManagement.Api.Features.AdvanceMilestones;

/// <summary>
/// When the scheduler moves a milestone (the domain only refuses to mark one due before its due date). Due dates are
/// calendar dates without a time zone, and "today" is the <b>UTC</b> calendar date of the current instant: one clock for
/// every replica and every patient, and the same date the domain checks, because the host passes UTC instants. So a
/// milestone due on 1 December becomes due at 00:00 UTC on 1 December, which is the evening of 30 November in the
/// Americas.
/// </summary>
internal static class MilestoneSchedule
{
    /// <summary>Gets the UTC calendar date of an instant.</summary>
    /// <param name="now">The instant.</param>
    /// <returns>The date.</returns>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime);

    /// <summary>
    /// Gets the latest due date that is past the grace period: a due milestone whose due date is <b>before</b> this
    /// date is missed.
    /// </summary>
    /// <param name="today">Today, in UTC.</param>
    /// <param name="gracePeriodDays">The grace period in days.</param>
    /// <returns>The cut-off date.</returns>
    public static DateOnly MissedBefore(DateOnly today, int gracePeriodDays) => today.AddDays(-gracePeriodDays);

    /// <summary>Returns whether a pending milestone should become due: its due date is today or earlier.</summary>
    /// <param name="milestone">The milestone.</param>
    /// <param name="today">Today, in UTC.</param>
    /// <returns><see langword="true"/> when the scheduler marks it due.</returns>
    public static bool ShouldBecomeDue(Milestone milestone, DateOnly today) =>
        milestone.Status == MilestoneStatus.Pending && milestone.DueDate <= today;

    /// <summary>Returns whether a due milestone should be missed: its due date is more than the grace period ago.</summary>
    /// <param name="milestone">The milestone.</param>
    /// <param name="today">Today, in UTC.</param>
    /// <param name="gracePeriodDays">The grace period in days.</param>
    /// <returns><see langword="true"/> when the scheduler marks it missed.</returns>
    public static bool ShouldBeMissed(Milestone milestone, DateOnly today, int gracePeriodDays) =>
        milestone.Status == MilestoneStatus.Due && milestone.DueDate < MissedBefore(today, gracePeriodDays);
}
