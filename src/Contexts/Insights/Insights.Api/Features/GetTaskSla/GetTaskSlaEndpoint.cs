using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using Insights.Api.Features.Shared;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Features.GetTaskSla;

/// <summary>The task SLA compliance chart.</summary>
/// <param name="From">The first day, in UTC.</param>
/// <param name="To">The last day, in UTC.</param>
/// <param name="CompletedOnTime">The tasks completed in the range by their due time.</param>
/// <param name="CompletedLate">The tasks completed in the range after their due time.</param>
/// <param name="ComplianceRate">The share completed on time, 0 to 1; <see langword="null"/> when none was completed.</param>
/// <param name="Days">One row per UTC day of completion, days ascending; zeros included.</param>
internal sealed record TaskSlaResponse(
    DateOnly From,
    DateOnly To,
    int CompletedOnTime,
    int CompletedLate,
    double? ComplianceRate,
    IReadOnlyList<TaskSlaDay> Days);

/// <summary>
/// Maps <c>GET /api/v1/insights/task-sla</c>: the tasks completed per UTC day, on time or late against their due time
/// (the task SLA compliance chart, #87).
/// </summary>
internal sealed class GetTaskSlaEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/task-sla", Handle)
            .WithName("GetTaskSla")
            .WithSummary("Get task SLA compliance")
            .WithDescription(
                "Returns, for each UTC day of the range, how many tasks were completed that day by their due time (on time) "
                + "and after it (late), with the totals and the compliance rate of the range. A task's due time is its SLA; "
                + "the latest due time it was given counts. The range defaults to the 30 days ending today; it may not be "
                + "longer than 366 days.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(InsightsApiExamples.GetTaskSla);

    private static async Task<Results<Ok<TaskSlaResponse>, ProblemHttpResult>> Handle(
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

        // The completions of the range, read on the partial index ix_task_state_completed_at; the day of completion is UTC.
        var start = new DateTimeOffset(range.From.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(range.To.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var completed = await db.Tasks.AsNoTracking()
            .Where(task => task.Status == CareTaskStatus.Completed && task.CompletedAt >= start && task.CompletedAt < end)
            .Select(task => new { task.CompletedAt, task.DueAt })
            .ToListAsync(cancellationToken);
        var byDay = completed
            .Where(task => task.DueAt is not null)
            .GroupBy(task => AlertDayStats.DayOf(task.CompletedAt!.Value))
            .ToDictionary(group => group.Key, group => (OnTime: group.Count(task => task.CompletedAt <= task.DueAt), Late: group.Count(task => task.CompletedAt > task.DueAt)));
        TaskSlaDay[] days =
        [
            .. InsightsReadModels.Days(range.From, range.To)
                .Select(day => byDay.TryGetValue(day, out var counts) ? new TaskSlaDay(day, counts.OnTime, counts.Late) : new TaskSlaDay(day, 0, 0)),
        ];

        var onTime = days.Sum(day => day.CompletedOnTime);
        var late = days.Sum(day => day.CompletedLate);
        double? rate = onTime + late == 0 ? null : (double)onTime / (onTime + late);
        return TypedResults.Ok(new TaskSlaResponse(range.From, range.To, onTime, late, rate, days));
    }
}
