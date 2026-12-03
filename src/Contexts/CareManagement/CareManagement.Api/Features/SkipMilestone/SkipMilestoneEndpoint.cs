using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using CareManagement.Api.Features.Shared;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.SkipMilestone;

/// <summary>
/// Maps <c>POST /api/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip</c>: skips a pending or due milestone that does
/// not apply, with a required reason, under optimistic concurrency (<c>If-Match</c> with the plan's <c>ETag</c>). When it
/// was the last open milestone, the plan completes.
/// </summary>
internal sealed class SkipMilestoneEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/milestones/{milestoneId:guid}:skip", Handle)
            .WithName("SkipMilestone")
            .WithSummary("Skip a milestone")
            .WithDescription(
                "Skips a pending or due milestone that does not apply to the patient; a reason is required. Requires If-Match "
                + "with the plan's ETag: 428 without it, 412 when the plan changed since it was read. A completed, missed or "
                + "skipped milestone, or a plan that is not active, is a 409. When the last open milestone is resolved, the "
                + "plan completes.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(CarePlanApiExamples.SkipMilestone);

    private static async Task<Results<Ok<CarePlanResponse>, ProblemHttpResult>> Handle(
        [Description("The case id.")][NotEmptyGuid] Guid id,
        [Description("The milestone id.")][NotEmptyGuid] Guid milestoneId,
        SkipMilestoneRequest request,
        SkipMilestoneHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, milestoneId, request, httpContext.Request.CheckIfMatch, cancellationToken);
        return MilestoneCommandResult.ToHttpResult(result, id, httpContext.Response);
    }
}
