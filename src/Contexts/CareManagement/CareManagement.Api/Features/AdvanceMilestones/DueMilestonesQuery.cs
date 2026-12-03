using CareBridge.BuildingBlocks.Data.Conventions;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Domain.CarePlans;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.AdvanceMilestones;

/// <summary>
/// The due-milestone query of the scheduler: the active care plans with milestones that should move now, a batch at a
/// time, with the plan's version as it was read. A milestone should move when it is Pending and its due date is today or
/// earlier (it becomes Due), or when it is Due and its due date is more than the grace period ago (it is Missed)
/// (<see cref="MilestoneSchedule"/>). Plans that are not active are left out: the domain changes their milestones no
/// more. Read-only and untracked; <see cref="AdvanceCarePlanHandler"/> changes one plan at a time.
/// </summary>
internal sealed class DueMilestonesQuery(CareManagementDbContext db)
{
    /// <summary>Finds the next batch.</summary>
    /// <param name="today">Today, the UTC calendar date (<see cref="MilestoneSchedule.Today"/>).</param>
    /// <param name="gracePeriodDays">The grace period in days.</param>
    /// <param name="batchSize">The largest number of plans to return.</param>
    /// <param name="exclude">Plans this run has already handled, so a plan that was skipped is not read again.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The plans and their milestones that should move, oldest plan first.</returns>
    public async Task<IReadOnlyList<DueCarePlan>> FindAsync(
        DateOnly today,
        int gracePeriodDays,
        int batchSize,
        IReadOnlyCollection<Guid> exclude,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exclude);

        var missedBefore = MilestoneSchedule.MissedBefore(today, gracePeriodDays);
        Guid[] excluded = [.. exclude];

        // The same rule as MilestoneSchedule.ShouldBecomeDue and ShouldBeMissed, in SQL.
        var plans = await db.CarePlans
            .AsNoTracking()
            .Where(plan => plan.Status == CarePlanStatus.Active && !excluded.Contains(plan.Id))
            .Where(plan => plan.Milestones.Any(milestone =>
                (milestone.Status == MilestoneStatus.Pending && milestone.DueDate <= today)
                || (milestone.Status == MilestoneStatus.Due && milestone.DueDate < missedBefore)))
            .OrderBy(plan => plan.CreatedAt)
            .ThenBy(plan => plan.Id)
            .Take(batchSize)
            .Select(plan => new
            {
                plan.Id,
                Version = EF.Property<uint>(plan, ConcurrencyToken.PropertyName),
                Milestones = plan.Milestones
                    .Where(milestone =>
                        (milestone.Status == MilestoneStatus.Pending && milestone.DueDate <= today)
                        || (milestone.Status == MilestoneStatus.Due && milestone.DueDate < missedBefore))
                    .Select(milestone => milestone.Id)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return [.. plans.Select(plan => new DueCarePlan(plan.Id, plan.Version, plan.Milestones))];
    }
}

/// <summary>An active care plan with milestones that should move.</summary>
/// <param name="CarePlanId">The plan.</param>
/// <param name="Version">The plan's version when it was read; the change is saved only if it is still current.</param>
/// <param name="MilestoneIds">The milestones that should become due or be missed, as of the read.</param>
internal sealed record DueCarePlan(Guid CarePlanId, uint Version, IReadOnlyList<Guid> MilestoneIds);
