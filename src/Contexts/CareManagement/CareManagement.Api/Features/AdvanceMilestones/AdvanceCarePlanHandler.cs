using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Messaging;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Api.Infrastructure.Telemetry;
using CareManagement.Domain.CarePlans;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.AdvanceMilestones;

/// <summary>
/// Moves the milestones of one care plan that the scheduler found (<see cref="DueMilestonesQuery"/>): Pending → Due on
/// the due date, Due → Missed after the grace period, both in one run for a milestone the scheduler reaches late. The
/// plan completes itself when the last milestone is missed. One plan, one transaction.
/// </summary>
/// <remarks>
/// Optimistic concurrency makes the scheduler safe on several replicas and next to coordinators: the plan is saved only
/// if its version is still the one the query read (EF Core's <c>WHERE xmin = ...</c> on the plan's row, which every
/// milestone change updates). A plan that changed in between, by a coordinator or another replica, is skipped and left
/// for the next run, which reads it again.
/// </remarks>
internal sealed class AdvanceCarePlanHandler(
    CareManagementDbContext db,
    IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork,
    CareManagementMetrics metrics)
{
    public async Task<AdvanceCarePlanResult> HandleAsync(
        DueCarePlan due,
        DateTimeOffset now,
        int gracePeriodDays,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);

        var plan = await db.CarePlansWithMilestones().SingleOrDefaultAsync(plan => plan.Id == due.CarePlanId, cancellationToken);
        if (plan is null)
        {
            return AdvanceCarePlanResult.Unchanged;
        }

        // Save only over the version the query read: a change since then makes the save fail instead of overwriting it.
        db.Entry(plan).Property<uint>(ConcurrencyToken.PropertyName).OriginalValue = due.Version;

        // The milestones are evaluated again on the loaded plan; the domain refuses whatever no longer applies.
        var today = MilestoneSchedule.Today(now);
        foreach (var milestone in plan.Milestones)
        {
            if (MilestoneSchedule.ShouldBecomeDue(milestone, today))
            {
                _ = plan.MarkMilestoneDue(milestone.Id, now);
            }

            if (MilestoneSchedule.ShouldBeMissed(milestone, today, gracePeriodDays))
            {
                _ = plan.MarkMilestoneMissed(milestone.Id, now);
            }
        }

        if (plan.DomainEvents.Count == 0)
        {
            return AdvanceCarePlanResult.Unchanged;
        }

        // milestone-missed joins the transaction through the outbox; a milestone that only became due publishes nothing
        // (consumers have its due date from care-plan-activated). A skipped save publishes nothing either.
        var domainEvents = plan.DequeueDomainEvents();
        await events.PublishAllAsync(IntegrationEventMapper.Map(domainEvents, plan), cancellationToken);

        try
        {
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return AdvanceCarePlanResult.Skipped;
        }

        metrics.CarePlanChanged(domainEvents);
        return AdvanceCarePlanResult.Advanced;
    }
}

/// <summary>What <see cref="AdvanceCarePlanHandler"/> did with a plan.</summary>
internal enum AdvanceCarePlanResult
{
    /// <summary>Milestones moved and the plan was saved.</summary>
    Advanced,

    /// <summary>Nothing was left to move when the plan was loaded.</summary>
    Unchanged,

    /// <summary>The plan changed after the query read it; nothing was saved, and the next run reads it again.</summary>
    Skipped,
}
