using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace SampleContext.Api.Features.GetExampleItem;

/// <summary>The response body of <c>GET /api/v1/example-items/{id}</c>.</summary>
internal sealed record GetExampleItemResponse(
    Guid Id,
    string Title,
    string Status,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);

/// <summary>
/// Maps <c>GET /api/v1/example-items/{id}</c>. The route value is validated by the built-in Minimal API validation
/// (an empty GUID is a <c>400</c>); a missing item is a <c>404</c> problem.
/// </summary>
internal sealed class GetExampleItemEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetExampleItem")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<Results<Ok<GetExampleItemResponse>, ProblemHttpResult>> Handle(
        [NotEmptyGuid] Guid id,
        GetExampleItemHandler handler,
        CancellationToken cancellationToken) =>
        await handler.HandleAsync(id, cancellationToken) is { } response
            ? TypedResults.Ok(response)
            : ApiProblems.NotFound($"Example item {id} does not exist.");
}
