using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;

namespace Monitoring.Api.Features.ResolveAlert;

/// <summary>The request body of <c>POST /api/v1/alerts/{id}:resolve</c>.</summary>
/// <param name="Note">What was done about the alert.</param>
internal sealed record ResolveAlertRequest(
    [property: Description("What was done about the alert, 1 to 1000 characters after trimming. Stored on the alert, never published in an event.")]
    [Required]
    string? Note) : IValidatableObject
{
    /// <summary>Checks the note with the domain's factory, so the API and the domain cannot disagree.</summary>
    /// <param name="validationContext">The validation context.</param>
    /// <returns>The problems.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ResolutionNote.Create(Note).Error is DomainError.ValidationFailed failed)
        {
            yield return new ValidationResult(failed.Problem, [nameof(Note)]);
        }
    }
}

/// <summary>
/// Maps <c>POST /api/v1/alerts/{id}:resolve</c>: Open or Acknowledged → Resolved with a note, recording who (the token's
/// subject) and when, under optimistic concurrency. Resolving an open alert directly is allowed: it is how the care
/// team dismisses an alert that needs no follow-up (PRD FR-4), and it leaves <c>acknowledgedAt</c> empty, so the
/// acknowledgement time is never faked. The <c>If-Match</c> header is required (<c>428</c> without it) and must be the
/// alert's current <c>ETag</c> (<c>412</c> otherwise). A resolved alert is a <c>409</c>. Publishes <c>alert-resolved</c>,
/// without the note, in the same transaction (outbox).
/// </summary>
internal sealed class ResolveAlertEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{id:guid}:resolve", Handle)
            .WithName("ResolveAlert")
            .WithSummary("Resolve an alert")
            .WithDescription(
                "Closes an open or acknowledged alert with a note of what was done; resolving an open alert directly "
                + "dismisses it. A later hit of the same rule raises a new alert. Requires If-Match with the alert's ETag: "
                + "428 without it, 412 when the alert changed since it was read. A resolved alert is a 409.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(AlertApiExamples.ResolveAlert);

    private static async Task<Results<Ok<AlertResponse>, ProblemHttpResult>> Handle(
        [Description("The alert id.")][NotEmptyGuid] Guid id,
        ResolveAlertRequest request,
        AlertCommandRunner runner,
        ICurrentActor currentActor,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        // The request validated the note already; Create cannot fail here.
        if (ResolutionNote.Create(request.Note) is not ResolutionNote note)
        {
            return DomainProblems.Validation(new Dictionary<string, string[]> { ["note"] = ["A resolution note is required."] });
        }

        var actor = currentActor.GetRequiredActor().Subject;
        var result = await runner.RunAsync(
            id,
            AlertAction.Resolve,
            httpContext.Request.CheckIfMatch,
            (alert, now) => alert.Resolve(note, actor, now),
            cancellationToken);
        return AlertCommandResponses.ToHttp(result, id, httpContext.Response);
    }
}
