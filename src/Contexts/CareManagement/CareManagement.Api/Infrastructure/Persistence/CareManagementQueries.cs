using CareBridge.BuildingBlocks.Data.Conventions;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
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
    /// Gets the version of a tracked case: PostgreSQL's <c>xmin</c>, which changes with every update of its row and which
    /// EF Core reads back after every save (<see cref="ConcurrencyToken"/>). The case's ETag is made from it.
    /// </summary>
    /// <param name="db">The context.</param>
    /// <param name="case">The tracked case.</param>
    /// <returns>The version.</returns>
    public static uint VersionOf(this CareManagementDbContext db, Case @case) =>
        db.Entry(@case).Property<uint>(ConcurrencyToken.PropertyName).CurrentValue;
}
