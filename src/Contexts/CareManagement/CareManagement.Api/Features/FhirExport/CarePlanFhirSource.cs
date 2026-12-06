using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Fhir;
using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using FhirResource = Hl7.Fhir.Model.Resource;

namespace CareManagement.Api.Features.FhirExport;

/// <summary>
/// The CarePlan export (#115): <c>GET /fhir/r4/CarePlan/{id}</c>, a care plan by its id, and
/// <c>GET /fhir/r4/CarePlan?patient:identifier=...</c>, the plans of a case (one today: intake creates exactly one per
/// case), newest first, with keyset pagination on (created, id). Both map the REST API's <see cref="CarePlanResponse"/>
/// (<see cref="CarePlanFhirMapper"/>), so the export shows what <c>GET /api/v1/cases/{id}/care-plan</c> shows to the same
/// caller under the same permission, careplans.read.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
internal sealed class CarePlanFhirSource(CareManagementDbContext db, CursorPaginator paginator) : IFhirExportSource
{
    /// <summary>The prefix of the cursor scope; the case id completes it, so a cursor of another case is refused.</summary>
    public const string CursorScopePrefix = "care-management.fhir-care-plans.";

    /// <inheritdoc />
    public static FhirExportResource Resource => FhirExports.CarePlan;

    /// <inheritdoc />
    public async Task<FhirResource?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var plan = await db.CarePlansWithMilestones().AsNoTracking().SingleOrDefaultAsync(plan => plan.Id == id, cancellationToken);
        return plan is null ? null : CarePlanFhirMapper.Map(CarePlanResponse.From(plan));
    }

    /// <inheritdoc />
    public async Task<PagedResponse<FhirResource>> SearchAsync(Guid caseId, string? cursor, int? pageSize, CancellationToken cancellationToken)
    {
        var page = paginator.ParseRequest<CarePlanCursor>(cursor, pageSize, CursorScopePrefix + caseId.ToString("N"));

        var plans = db.CarePlansWithMilestones().AsNoTracking().Where(plan => plan.CaseId == caseId);
        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC. PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var at = after.CreatedAt.ToUniversalTime();
            var id = after.Id;
            plans = plans.Where(plan => plan.CreatedAt < at || (plan.CreatedAt == at && plan.Id.CompareTo(id) < 0));
        }

        var rows = await plans
            .OrderByDescending(plan => plan.CreatedAt)
            .ThenByDescending(plan => plan.Id)
            .Take(page.FetchSize)
            .ToListAsync(cancellationToken);

        var found = paginator.ToPage(rows.ConvertAll(CarePlanResponse.From), page, plan => new CarePlanCursor(plan.CreatedAt, plan.Id));
        return new PagedResponse<FhirResource>([.. found.Items.Select(CarePlanFhirMapper.Map)], found.NextCursor, found.HasMore);
    }
}

/// <summary>The keyset of a case's plans: the last item's creation time and id.</summary>
/// <param name="CreatedAt">When the plan was created.</param>
/// <param name="Id">The plan id.</param>
internal sealed record CarePlanCursor(DateTimeOffset CreatedAt, Guid Id);
