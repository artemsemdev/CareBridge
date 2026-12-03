using CareBridge.BuildingBlocks.Data.Conventions;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>The loading rules the features share: how a plan comes with its milestones and how a case's version is read.</summary>
internal static class CareManagementQueries
{
    /// <summary>Gets the care plans with their milestones, in template order.</summary>
    /// <param name="db">The context.</param>
    /// <returns>The query.</returns>
    public static IQueryable<CarePlan> CarePlansWithMilestones(this CareManagementDbContext db) =>
        db.CarePlans.Include(plan => plan.Milestones.OrderBy(
            milestone => EF.Property<int>(milestone, MilestoneConfiguration.PositionProperty)));

    /// <summary>
    /// Loads the current care plan of a case, with its milestones: the newest one. Intake creates exactly one plan per
    /// case today; the order keeps the rule unambiguous if a case is ever re-planned.
    /// </summary>
    /// <param name="db">The context.</param>
    /// <param name="caseId">The case.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The plan, or <see langword="null"/> when the case has none.</returns>
    public static Task<CarePlan?> FindCurrentCarePlanAsync(this CareManagementDbContext db, Guid caseId, CancellationToken cancellationToken) =>
        db.CarePlansWithMilestones()
            .Where(plan => plan.CaseId == caseId)
            .OrderByDescending(plan => plan.CreatedAt)
            .ThenByDescending(plan => plan.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Loads the current care plan of a case, tracked and with its milestones, and tells a case without a plan from a case
    /// that does not exist: both are a <c>404</c>, with different details.
    /// </summary>
    /// <param name="db">The context.</param>
    /// <param name="caseId">The case.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Whether the case exists, and its current plan, or <see langword="null"/> when it has none.</returns>
    public static async Task<(bool CaseExists, CarePlan? Plan)> FindCaseAndCurrentCarePlanAsync(
        this CareManagementDbContext db,
        Guid caseId,
        CancellationToken cancellationToken)
    {
        var plan = await db.FindCurrentCarePlanAsync(caseId, cancellationToken);
        return plan is not null
            ? (true, plan)
            : (await db.Cases.AnyAsync(@case => @case.Id == caseId, cancellationToken), null);
    }

    /// <summary>
    /// Gets the version of a tracked case or care plan: PostgreSQL's <c>xmin</c> of its row, which changes with every
    /// update and which EF Core reads back after every save (<see cref="ConcurrencyToken"/>). A care plan's row is updated
    /// with every change to one of its milestones (<see cref="CarePlanConfiguration.VersionPlansWithChangedMilestones"/>),
    /// so its version covers the whole aggregate. The ETags of cases and plans are made from it.
    /// </summary>
    /// <typeparam name="TAggregate">The aggregate type, <see cref="Case"/> or <see cref="CarePlan"/>.</typeparam>
    /// <param name="db">The context.</param>
    /// <param name="aggregate">The tracked aggregate root.</param>
    /// <returns>The version.</returns>
    public static uint VersionOf<TAggregate>(this CareManagementDbContext db, TAggregate aggregate)
        where TAggregate : AggregateRoot =>
        db.Entry(aggregate).Property<uint>(ConcurrencyToken.PropertyName).CurrentValue;
}
