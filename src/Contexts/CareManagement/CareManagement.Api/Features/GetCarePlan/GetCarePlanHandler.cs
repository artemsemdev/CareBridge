using CareManagement.Api.Features.Shared;
using CareManagement.Api.Infrastructure.Persistence;

namespace CareManagement.Api.Features.GetCarePlan;

/// <summary>Loads the current care plan of a case with its milestones, or says why there is none.</summary>
internal sealed class GetCarePlanHandler(CareManagementDbContext db)
{
    public async Task<GetCarePlanResult> HandleAsync(Guid caseId, CancellationToken cancellationToken)
    {
        // Tracked, not AsNoTracking: the entity tag is the xmin shadow property, which only a tracked entry exposes.
        var (caseExists, plan) = await db.FindCaseAndCurrentCarePlanAsync(caseId, cancellationToken);
        return (caseExists, plan) switch
        {
            (_, { } found) => new GetCarePlanResult.Found(CarePlanRepresentation.From(found, db.VersionOf(found))),
            (true, null) => new GetCarePlanResult.NoCarePlan(),
            (false, null) => new GetCarePlanResult.CaseNotFound(),
        };
    }
}

/// <summary>What <see cref="GetCarePlanHandler"/> found.</summary>
internal abstract record GetCarePlanResult
{
    private GetCarePlanResult()
    {
    }

    /// <summary>The plan and its version.</summary>
    /// <param name="Plan">The plan.</param>
    public sealed record Found(CarePlanRepresentation Plan) : GetCarePlanResult;

    /// <summary>The case does not exist: <c>404</c>.</summary>
    public sealed record CaseNotFound : GetCarePlanResult;

    /// <summary>The case exists but has no care plan: <c>404</c>.</summary>
    public sealed record NoCarePlan : GetCarePlanResult;
}
