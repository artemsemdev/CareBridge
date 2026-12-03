using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.GetCase;

/// <summary>Loads a case and its current plan, or returns <see langword="null"/> when the case does not exist.</summary>
internal sealed class GetCaseHandler(CareManagementDbContext db)
{
    public async Task<CaseRepresentation?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        // Tracked, not AsNoTracking: the entity tag is the xmin shadow property, which only a tracked entry exposes.
        var @case = await db.Cases.SingleOrDefaultAsync(@case => @case.Id == id, cancellationToken);
        if (@case is null)
        {
            return null;
        }

        var plan = await db.FindCurrentCarePlanAsync(id, cancellationToken);
        return CaseRepresentation.From(@case, plan, db.VersionOf(@case));
    }
}
