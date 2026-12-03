using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Idempotency;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.RecordObservation;

/// <summary>
/// Maps <c>POST /api/v1/observations</c>: records one reading for a case. Returns <c>201</c> with <c>Location</c> and the
/// observation. A reading outside its type's plausible range, in another unit or at an impossible time is a <c>400</c>
/// validation problem. The <c>Idempotency-Key</c> header is required: a device or a double click that retries replays
/// the first response instead of storing the reading twice.
/// </summary>
internal sealed class RecordObservationEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("RecordObservation")
            .WithSummary("Record an observation")
            .WithDescription(
                "Records one reading for a case: a LOINC code, a value in the code's UCUM unit, when it was taken and "
                + "where it came from. The value must be plausible for the code. The Idempotency-Key header is required, "
                + "so that a retry does not record the reading twice.")
            .ProducesValidationProblem()
            .WithIdempotency(required: true)
            .AddOpenApiOperationTransformer(ObservationApiExamples.RecordObservation);

    private static async Task<Results<Created<ObservationResponse>, ProblemHttpResult>> Handle(
        RecordObservationRequest request,
        RecordObservationHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        if (result.Value is not Observation recorded)
        {
            return DomainProblems.ToProblem(result.Error!);
        }

        return TypedResults.Created($"/api/v1/observations/{recorded.Id}", ObservationResponse.From(recorded));
    }
}
