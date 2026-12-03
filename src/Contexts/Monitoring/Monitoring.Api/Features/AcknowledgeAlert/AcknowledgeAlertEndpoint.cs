using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using CareBridge.BuildingBlocks.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Alerts;

namespace Monitoring.Api.Features.AcknowledgeAlert;

/// <summary>
/// Maps <c>POST /api/v1/alerts/{id}:acknowledge</c>: Open → Acknowledged, recording who (the token's subject) and when,
/// under optimistic concurrency. The <c>If-Match</c> header is required (<c>428</c> without it) and must be the alert's
/// current <c>ETag</c> (<c>412</c> otherwise). An alert that is already acknowledged or resolved is a <c>409</c>. Publishes
/// <c>alert-acknowledged</c> in the same transaction (outbox). The request has no body.
/// </summary>
/// <remarks>
/// The route is a complex segment, <c>{id:guid}:acknowledge</c>: the custom-method style of resource-oriented APIs
/// (AIP-136), which ASP.NET Core routing matches as a parameter followed by the literal <c>:acknowledge</c>.
/// </remarks>
internal sealed class AcknowledgeAlertEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{id:guid}:acknowledge", Handle)
            .WithName("AcknowledgeAlert")
            .WithSummary("Acknowledge an alert")
            .WithDescription(
                "Marks an open alert as seen by the care team: it moves to acknowledged with the user and the time, and "
                + "stops counting toward escalation. Requires If-Match with the alert's ETag: 428 without it, 412 when the "
                + "alert changed since it was read. An alert that is acknowledged or resolved already is a 409.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(AlertApiExamples.AcknowledgeAlert);

    private static async Task<Results<Ok<AlertResponse>, ProblemHttpResult>> Handle(
        [Description("The alert id.")][NotEmptyGuid] Guid id,
        AlertCommandRunner runner,
        ICurrentActor currentActor,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var actor = currentActor.GetRequiredActor().Subject;
        var result = await runner.RunAsync(
            id,
            AlertAction.Acknowledge,
            httpContext.Request.CheckIfMatch,
            (alert, now) => alert.Acknowledge(actor, now),
            cancellationToken);
        return AlertCommandResponses.ToHttp(result, id, httpContext.Response);
    }
}
