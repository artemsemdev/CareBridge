using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using Coordination.Api.Features.Shared;
using Coordination.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Features.GetTask;

/// <summary>
/// Maps <c>GET /api/v1/tasks/{id}</c>: one task, with its version as the <c>ETag</c> header (and the <c>etag</c> field),
/// which every command on the task requires in <c>If-Match</c>. A missing task is a <c>404</c>.
/// </summary>
internal sealed class GetTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{id:guid}", Handle)
            .WithName("GetTask")
            .WithSummary("Get a task")
            .WithDescription(
                "Returns one task. The ETag header (also the etag field) is the task's version: send it in If-Match to "
                + "start, complete, defer, reopen, cancel or assign the task.")
            .WithEntityTag()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AddOpenApiOperationTransformer(TaskApiExamples.GetTask);

    private static async Task<Results<Ok<TaskResponse>, ProblemHttpResult>> Handle(
        [Description("The task id.")][NotEmptyGuid] Guid id,
        GetTaskHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        if (await handler.HandleAsync(id, cancellationToken) is not { } found)
        {
            return ApiProblems.NotFound(TaskCommandResponses.NotFoundDetail(id));
        }

        response.SetEntityTag(found.Etag);
        return TypedResults.Ok(found);
    }
}

/// <summary>Loads a task with its version, or returns <see langword="null"/> when it does not exist.</summary>
/// <param name="db">The context.</param>
/// <param name="clock">The clock: what overdue means now.</param>
internal sealed class GetTaskHandler(CoordinationDbContext db, TimeProvider clock)
{
    public async Task<TaskResponse?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        // Tracked, not AsNoTracking: the version (xmin) is a shadow property, read from the entry.
        var task = await db.Tasks.SingleOrDefaultAsync(task => task.Id == id, cancellationToken);
        return task is null ? null : TaskResponse.From(task, db.VersionOf(task), clock.GetUtcNow());
    }
}
