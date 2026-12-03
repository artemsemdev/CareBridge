using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using CareManagement.Api.Features.Shared;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.GetCase;

/// <summary>
/// Maps <c>GET /api/v1/cases/{id}</c>: the case with its current care plan, and its version as <c>ETag</c>. An empty
/// GUID is a <c>400</c>; a missing case is a <c>404</c> problem.
/// </summary>
internal sealed class GetCaseEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetCase")
            .WithSummary("Get a case")
            .WithDescription(
                "Returns the case with a summary of its current care plan. The ETag header is the case's version: send it "
                + "back in If-Match to change the case.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithEntityTag()
            .AddOpenApiOperationTransformer(CaseApiExamples.GetCase);

    private static async Task<Results<Ok<CaseResponse>, ProblemHttpResult>> Handle(
        [Description("The case id.")][NotEmptyGuid] Guid id,
        GetCaseHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (await handler.HandleAsync(id, cancellationToken) is not { } found)
        {
            return ApiProblems.NotFound($"Case {id} does not exist.");
        }

        response.SetEntityTag(found.EntityTag);
        return TypedResults.Ok(found.Body);
    }
}
