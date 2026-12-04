using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using Insights.Api.Features.Shared;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Features.GetAlertStats;

/// <summary>The alerts-per-day chart.</summary>
/// <param name="From">The first day, in UTC.</param>
/// <param name="To">The last day, in UTC.</param>
/// <param name="Days">One row per day and severity, days ascending, severities from low to critical; zeros included.</param>
internal sealed record AlertStatsResponse(DateOnly From, DateOnly To, IReadOnlyList<AlertDayStats> Days);

/// <summary>
/// Maps <c>GET /api/v1/insights/alert-stats</c>: alerts raised, acknowledged, escalated and resolved per UTC day and
/// severity, from the <c>alert_stats_daily</c> projection (the alerts-per-day chart, #87).
/// </summary>
internal sealed class GetAlertStatsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/alert-stats", Handle)
            .WithName("GetAlertStats")
            .WithSummary("Get alerts per day")
            .WithDescription(
                "Returns, for each UTC day of the range and each severity, how many alerts were raised, acknowledged, "
                + "escalated and resolved that day. Days without alerts are included with zeros. The range defaults to the 30 "
                + "days ending today; it may not be longer than 366 days.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(InsightsApiExamples.GetAlertStats);

    private static async Task<Results<Ok<AlertStatsResponse>, ProblemHttpResult>> Handle(
        [Description("The first day (UTC), for example 2026-11-05. Default: 29 days before to.")] DateOnly? from,
        [Description("The last day (UTC), included. Default: today.")] DateOnly? to,
        InsightsDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (QueryParameters.Range(from, to, clock.GetUtcNow(), errors) is not { } range)
        {
            return QueryParameters.Validation(errors);
        }

        var stored = await db.AlertDays.AsNoTracking()
            .Where(row => row.Day >= range.From && row.Day <= range.To)
            .ToDictionaryAsync(row => (row.Day, row.Severity), cancellationToken);
        AlertDayStats[] days =
        [
            .. InsightsReadModels.Days(range.From, range.To).SelectMany(day => Enum.GetValues<AlertSeverity>().Select(severity =>
                stored.TryGetValue((day, severity), out var row) ? row : new AlertDayStats(day, severity, 0, 0, 0, 0))),
        ];
        return TypedResults.Ok(new AlertStatsResponse(range.From, range.To, days));
    }
}
