using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.Shared;

namespace Monitoring.Api.Features.GetObservation;

/// <summary>
/// Maps <c>GET /api/v1/observations/{id}</c>: one observation. An empty GUID is a <c>400</c>; a missing observation is a
/// <c>404</c> problem. Observations never change, so there is no <c>ETag</c>.
/// </summary>
internal sealed class GetObservationEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetObservation")
            .WithSummary("Get an observation")
            .WithDescription("Returns one recorded reading.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(ObservationApiExamples.GetObservation);

    private static async Task<Results<Ok<ObservationResponse>, ProblemHttpResult>> Handle(
        [Description("The observation id.")][NotEmptyGuid] Guid id,
        GetObservationHandler handler,
        CancellationToken cancellationToken)
    {
        if (await handler.HandleAsync(id, cancellationToken) is not { } found)
        {
            return ApiProblems.NotFound($"Observation {id} does not exist.");
        }

        return TypedResults.Ok(found);
    }
}
