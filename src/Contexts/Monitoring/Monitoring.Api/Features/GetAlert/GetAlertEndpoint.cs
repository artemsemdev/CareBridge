using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;

namespace Monitoring.Api.Features.GetAlert;

/// <summary>
/// Maps <c>GET /api/v1/alerts/{id}</c>: one alert, with its version as the <c>ETag</c> header (and the <c>etag</c>
/// field), which <c>:acknowledge</c> and <c>:resolve</c> require in <c>If-Match</c>. A missing alert is a <c>404</c>.
/// </summary>
internal sealed class GetAlertEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetAlert")
            .WithSummary("Get an alert")
            .WithDescription(
                "Returns one alert with its triage state and evidence. The ETag header (also the etag field) is the "
                + "alert's version: send it in If-Match to acknowledge or resolve the alert.")
            .WithEntityTag()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(AlertApiExamples.GetAlert);

    private static async Task<Results<Ok<AlertResponse>, ProblemHttpResult>> Handle(
        [Description("The alert id.")][NotEmptyGuid] Guid id,
        GetAlertHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (await handler.HandleAsync(id, cancellationToken) is not { } found)
        {
            return ApiProblems.NotFound($"Alert {id} does not exist.");
        }

        response.SetEntityTag(found.Etag);
        return TypedResults.Ok(found);
    }
}

/// <summary>Loads an alert with its version, or returns <see langword="null"/> when it does not exist.</summary>
/// <param name="db">The context.</param>
/// <param name="options">The alert settings: the SLA behind <c>escalationDueAt</c>.</param>
internal sealed class GetAlertHandler(MonitoringDbContext db, IOptions<AlertOptions> options)
{
    public async Task<AlertResponse?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        // Tracked, not AsNoTracking: the version (xmin) is a shadow property, read from the entry.
        var alert = await db.Alerts.SingleOrDefaultAsync(alert => alert.Id == id, cancellationToken);
        return alert is null ? null : AlertResponse.From(alert, db.VersionOf(alert), options.Value.CriticalAcknowledgementSla);
    }
}
