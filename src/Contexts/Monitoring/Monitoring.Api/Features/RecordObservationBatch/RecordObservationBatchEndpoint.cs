using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Idempotency;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.RecordObservation;
using Monitoring.Api.Features.Shared;

namespace Monitoring.Api.Features.RecordObservationBatch;

/// <summary>The request body of <c>POST /api/v1/observations:batch</c>.</summary>
/// <param name="Items">The readings, each checked like the body of <c>POST /api/v1/observations</c>.</param>
internal sealed record RecordObservationBatchRequest(
    [property: Description("1 to 500 readings, of one case or of several. Each is checked like the body of POST /api/v1/observations.")]
    [Required]
    [Length(1, RecordObservationBatchRequest.MaxItems)]
    IReadOnlyList<RecordObservationRequest>? Items)
{
    /// <summary>The most readings one batch may carry.</summary>
    public const int MaxItems = 500;
}

/// <summary>The response of <c>POST /api/v1/observations:batch</c>.</summary>
/// <param name="Items">The recorded observations, in the order of the request's items.</param>
internal sealed record RecordObservationBatchResponse(
    [property: Description("The recorded observations, in the order of the request's items.")]
    IReadOnlyList<ObservationResponse> Items);

/// <summary>
/// Maps <c>POST /api/v1/observations:batch</c>: records up to 500 readings at once, all or nothing (see the Monitoring
/// README, "Batch ingest"). If any item is invalid the response is a <c>400</c> validation problem that lists every
/// problem by item (<c>items[3].value</c>) and nothing is stored; otherwise every reading is stored in one transaction
/// and the response is <c>200</c> with the observations in request order. The <c>Idempotency-Key</c> header is
/// required: one key, one outcome for the whole batch.
/// </summary>
internal sealed class RecordObservationBatchEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("RecordObservationBatch")
            .WithSummary("Record a batch of observations")
            .WithDescription(
                "Records 1 to 500 readings in one transaction, all or nothing: if any item is invalid, the 400 response "
                + "lists every problem by item (items[3].value) and no reading is stored. On success the response lists "
                + "the observations in the order of the request. The Idempotency-Key header is required, so that a retry "
                + "replays the first outcome instead of recording the batch twice.")
            .ProducesValidationProblem()
            .WithIdempotency(required: true)
            .AddOpenApiOperationTransformer(ObservationApiExamples.RecordObservationBatch);

    private static async Task<Results<Ok<RecordObservationBatchResponse>, ProblemHttpResult>> Handle(
        RecordObservationBatchRequest request,
        RecordObservationBatchHandler handler,
        CancellationToken cancellationToken)
    {
        return await handler.HandleAsync(request, cancellationToken) switch
        {
            RecordedBatch recorded => TypedResults.Ok(new RecordObservationBatchResponse([.. recorded.Observations.Select(ObservationResponse.From)])),
            RejectedBatchItem rejected => DomainProblems.ToProblem(rejected.Error, $"items[{rejected.Index}]."),
        };
    }
}
