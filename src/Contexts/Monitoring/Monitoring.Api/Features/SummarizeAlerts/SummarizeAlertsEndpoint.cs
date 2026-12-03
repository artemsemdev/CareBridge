using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.SummarizeAlerts;

/// <summary>
/// Maps <c>GET /api/v1/alerts:summarize</c>: the counters of the triage queue (the open-alert badge, the dashboard
/// tiles), for every case or one: the open and the acknowledged alerts by severity, and how many open alerts are
/// escalated. Resolved alerts are not counted. One grouped query over <c>ix_alerts_status_severity</c>.
/// </summary>
internal sealed class SummarizeAlertsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("SummarizeAlerts")
            .WithSummary("Count the alerts that need attention")
            .WithDescription(
                "Returns the open and the acknowledged alerts by severity, and how many open alerts are escalated (critical "
                + "and not acknowledged within the SLA), for every case or for one. Resolved alerts are not counted.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(AlertApiExamples.SummarizeAlerts);

    private static async Task<Results<Ok<AlertSummaryResponse>, ProblemHttpResult>> Handle(
        [Description("Only the alerts of this case.")] Guid? caseId,
        SummarizeAlertsHandler handler,
        CancellationToken cancellationToken)
    {
        if (caseId == Guid.Empty)
        {
            return DomainProblems.Validation(new Dictionary<string, string[]> { ["caseId"] = ["The caseId must not be the empty GUID."] });
        }

        return TypedResults.Ok(await handler.HandleAsync(caseId, cancellationToken));
    }
}

/// <summary>Counts the alerts that are not resolved by status and severity, and the escalated open ones.</summary>
/// <param name="db">The context.</param>
internal sealed class SummarizeAlertsHandler(MonitoringDbContext db)
{
    public async Task<AlertSummaryResponse> HandleAsync(Guid? caseId, CancellationToken cancellationToken)
    {
        var alerts = db.Alerts.AsNoTracking().Where(alert => alert.Status != AlertStatus.Resolved);
        if (caseId is { } id)
        {
            alerts = alerts.Where(alert => alert.CaseId == id);
        }

        var groups = await alerts
            .GroupBy(alert => new { alert.Status, alert.Severity })
            .Select(group => new
            {
                group.Key.Status,
                group.Key.Severity,
                Count = group.Count(),
                Escalated = group.Count(alert => alert.EscalatedAt != null),
            })
            .ToListAsync(cancellationToken);

        AlertCounts Counts(AlertStatus status)
        {
            int Of(Severity severity) => groups.Where(group => group.Status == status && group.Severity == severity).Sum(group => group.Count);
            return new AlertCounts(Of(Severity.Low), Of(Severity.Medium), Of(Severity.High), Of(Severity.Critical));
        }

        var escalated = groups.Where(group => group.Status == AlertStatus.Open).Sum(group => group.Escalated);
        return new AlertSummaryResponse(Counts(AlertStatus.Open), Counts(AlertStatus.Acknowledged), escalated);
    }
}

/// <summary>The response of <c>GET /api/v1/alerts:summarize</c>.</summary>
/// <param name="Open">The open alerts.</param>
/// <param name="Acknowledged">The acknowledged alerts.</param>
/// <param name="Escalated">The escalated open alerts.</param>
internal sealed record AlertSummaryResponse(
    [property: Description("The open alerts by severity: the triage queue.")]
    AlertCounts Open,
    [property: Description("The acknowledged alerts by severity: seen, not resolved yet.")]
    AlertCounts Acknowledged,
    [property: Description("How many open alerts are escalated: critical, and nobody acknowledged them within the SLA.")]
    int Escalated);

/// <summary>Alert counts by severity.</summary>
/// <param name="Low">Low.</param>
/// <param name="Medium">Medium.</param>
/// <param name="High">High.</param>
/// <param name="Critical">Critical.</param>
internal sealed record AlertCounts(int Low, int Medium, int High, int Critical)
{
    /// <summary>Gets the sum of the severities.</summary>
    [Description("The sum of the severities.")]
    public int Total => Low + Medium + High + Critical;
}
