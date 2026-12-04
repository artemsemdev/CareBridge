using CareBridge.BuildingBlocks.Api.Endpoints;
using Insights.Api.Features.Shared;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Features.GetWorkload;

/// <summary>The workload-by-coordinator chart.</summary>
/// <param name="AsOf">The time the overdue counts were decided at.</param>
/// <param name="Items">One row per assignee with open tasks, the busiest first; the unassigned tasks last, with no assignee.</param>
internal sealed record WorkloadResponse(DateTimeOffset AsOf, IReadOnlyList<CoordinatorWorkload> Items);

/// <summary>
/// Maps <c>GET /api/v1/insights/workload</c>: the open tasks per assignee and how many of them are overdue (the
/// workload-by-coordinator chart, #87).
/// </summary>
internal sealed class GetWorkloadEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/workload", Handle)
            .WithName("GetWorkload")
            .WithSummary("Get the workload by coordinator")
            .WithDescription(
                "Returns the open tasks (open, in progress or deferred) of each assignee, the busiest first, and how many of "
                + "them are overdue as of asOf. The unassigned tasks come last, in a row without an assignee. Assignees are "
                + "user ids; the client resolves their names.")
            .AddOpenApiOperationTransformer(InsightsApiExamples.GetWorkload);

    private static async Task<Ok<WorkloadResponse>> Handle(InsightsDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var asOf = clock.GetUtcNow();
        var openStatuses = TaskState.OpenStatuses.Cast<CareTaskStatus?>().ToList();
        var rows = await db.Tasks.AsNoTracking()
            .Where(task => openStatuses.Contains(task.Status))
            .GroupBy(task => task.AssigneeUserId)
            .Select(group => new CoordinatorWorkload(group.Key, group.Count(), group.Count(task => task.DueAt < asOf)))
            .ToListAsync(cancellationToken);

        // The order of InsightsReadModels.Workload; a handful of rows, so it is applied here rather than in SQL.
        CoordinatorWorkload[] items =
        [
            .. rows.OrderBy(row => row.AssigneeUserId is null).ThenByDescending(row => row.OpenTasks).ThenBy(row => row.AssigneeUserId),
        ];
        return TypedResults.Ok(new WorkloadResponse(asOf, items));
    }
}
