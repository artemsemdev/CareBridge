using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using CareManagement.Api.Features.Shared;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.CompleteMilestone;

/// <summary>
/// Maps <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete</c>: completes a pending or due milestone
/// of the case's current care plan under optimistic concurrency (<c>If-Match</c> with the plan's <c>ETag</c>: <c>428</c>
/// without it, <c>412</c> when stale). The body is optional: without one, a coordinator completed the milestone. Completing
/// a completed milestone changes nothing and returns <c>200</c> with the plan, even with a stale <c>If-Match</c>. When it
/// was the last open milestone, the plan completes.
/// </summary>
/// <remarks>
/// The route ends in a custom method, <c>{milestoneId:guid}:complete</c> (AIP-136), like <c>{id:guid}:transition</c>.
/// </remarks>
internal sealed class CompleteMilestoneEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/milestones/{milestoneId:guid}:complete", Handle)
            .WithName("CompleteMilestone")
            .WithSummary("Complete a milestone")
            .WithDescription(
                "Completes a pending or due milestone of the case's care plan. The body is optional: without one, a coordinator "
                + "completed it; with source task or appointment and a referenceId, that task or appointment did. Requires "
                + "If-Match with the plan's ETag: 428 without it, 412 when the plan changed since it was read. Completing a "
                + "completed milestone changes nothing and returns 200. A missed or skipped milestone, or a plan that is not "
                + "active, is a 409. When the last open milestone is resolved, the plan completes.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(CarePlanApiExamples.CompleteMilestone);

    private static async Task<Results<Ok<CarePlanResponse>, ProblemHttpResult>> Handle(
        [Description("The case id.")][NotEmptyGuid] Guid id,
        [Description("The milestone id.")][NotEmptyGuid] Guid milestoneId,
        CompleteMilestoneRequest? request,
        CompleteMilestoneHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, milestoneId, request, httpContext.Request.CheckIfMatch, cancellationToken);
        return MilestoneCommandResult.ToHttpResult(result, id, httpContext.Response);
    }
}
