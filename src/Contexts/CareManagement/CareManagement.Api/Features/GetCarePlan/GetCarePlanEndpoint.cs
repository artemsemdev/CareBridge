using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using CareManagement.Api.Features.Shared;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.GetCarePlan;

/// <summary>
/// Maps <c>GET /api/v1/cases/{id}/care-plan</c>: the case's current care plan in full (milestones with how each was
/// resolved, and progress counts), and the plan's version as <c>ETag</c>. An empty GUID is a <c>400</c>; a missing case,
/// or a case without a plan, is a <c>404</c> problem.
/// </summary>
internal sealed class GetCarePlanEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet(string.Empty, Handle)
            .WithName("GetCarePlan")
            .WithSummary("Get the care plan of a case")
            .WithDescription(
                "Returns the case's current care plan: its template, status, progress and every milestone with its due date "
                + "and how it was resolved. The ETag header is the plan's version, which changes with any milestone: send it "
                + "back in If-Match to complete or skip a milestone.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithEntityTag()
            .AddOpenApiOperationTransformer(CarePlanApiExamples.GetCarePlan);

    private static async Task<Results<Ok<CarePlanResponse>, ProblemHttpResult>> Handle(
        [Description("The case id.")][NotEmptyGuid] Guid id,
        GetCarePlanHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        switch (await handler.HandleAsync(id, cancellationToken))
        {
            case GetCarePlanResult.Found found:
                response.SetEntityTag(found.Plan.EntityTag);
                return TypedResults.Ok(found.Plan.Body);
            case GetCarePlanResult.NoCarePlan:
                return ApiProblems.NotFound($"Case {id} has no care plan.");
            default:
                return ApiProblems.NotFound($"Case {id} does not exist.");
        }
    }
}
