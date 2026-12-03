using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;
using Monitoring.Api.Features.Shared;

namespace Monitoring.Api.Features.BatchAcknowledgeAlerts;

/// <summary>The request body of <c>POST /api/v1/alerts:batchAcknowledge</c>.</summary>
/// <param name="Items">The alerts to acknowledge.</param>
internal sealed record BatchAcknowledgeAlertsRequest(
    [property: Description("The alerts to acknowledge, 1 to 100, each with the etag it was read with. An id may appear once.")]
    [Required]
    [Length(1, BatchAcknowledgeAlertsRequest.MaxItems)]
    IReadOnlyList<BatchAcknowledgeAlertItem>? Items) : IValidatableObject
{
    /// <summary>The most alerts one request acknowledges.</summary>
    public const int MaxItems = 100;

    /// <summary>Refuses an id that appears twice: each item must have one outcome.</summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var seen = new HashSet<Guid>();
        for (var index = 0; index < (Items?.Count ?? 0); index++)
        {
            if (Items![index] is { Id: { } id } && !seen.Add(id))
            {
                yield return new ValidationResult("The alert appears more than once in the batch.", [$"items[{index}].id"]);
            }
        }
    }
}

/// <summary>One alert to acknowledge.</summary>
/// <param name="Id">The alert.</param>
/// <param name="Etag">The version it was read with.</param>
internal sealed record BatchAcknowledgeAlertItem(
    [property: Description("The alert id.")]
    [Required]
    Guid? Id,
    [property: Description("The alert's etag as the list or GET returned it, quotes included, for example \"4711\".")]
    [Required]
    [MinLength(1)]
    string? Etag) : IValidatableObject
{
    /// <summary>Refuses an etag that is not a strong entity tag, the only kind the API issues.</summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Etag is { Length: > 0 } && (!EntityTagHeaderValue.TryParse(Etag, out var tag) || tag.IsWeak || tag.Equals(EntityTagHeaderValue.Any)))
        {
            yield return new ValidationResult("The etag must be a strong entity tag in quotes, as the alert's etag field gives it.", [nameof(Etag)]);
        }
    }
}

/// <summary>
/// Maps <c>POST /api/v1/alerts:batchAcknowledge</c>: acknowledges up to 100 alerts at once (AIP-136 custom method on the
/// collection, AIP-233 style batch), each under its own entity tag. Every item runs in its own transaction, so the batch
/// is <b>not</b> atomic: the response is <c>200</c> with one result per item, in request order, whatever happened to
/// each; one stale or already handled alert does not undo the others. A request that is not valid (no items, more than
/// 100, a repeated id, a missing or malformed etag) is a <c>400</c> and acknowledges nothing.
/// </summary>
internal sealed class BatchAcknowledgeAlertsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("BatchAcknowledgeAlerts")
            .WithSummary("Acknowledge several alerts")
            .WithDescription(
                "Acknowledges up to 100 alerts, each with the etag it was read with. Each item is applied on its own, so "
                + "the batch is not atomic: the response is 200 with one result per item in request order, whose outcome "
                + "is acknowledged (with the alert and its new etag), notFound, preconditionFailed (the alert changed "
                + "since it was read; etag is its current version) or conflict (it is acknowledged or resolved already). "
                + "An invalid request is a 400 and acknowledges nothing.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(AlertApiExamples.BatchAcknowledgeAlerts);

    private static async Task<Results<Ok<BatchAcknowledgeAlertsResponse>, ProblemHttpResult>> Handle(
        BatchAcknowledgeAlertsRequest request,
        BatchAcknowledgeAlertsHandler handler,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        var actor = currentActor.GetRequiredActor().Subject;
        return TypedResults.Ok(await handler.HandleAsync(request, actor, cancellationToken));
    }
}
