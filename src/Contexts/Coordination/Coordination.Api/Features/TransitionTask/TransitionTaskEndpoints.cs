using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Validation;
using CareBridge.BuildingBlocks.Security;
using Coordination.Api.Features.Shared;
using Coordination.Domain.CareTasks;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Coordination.Api.Features.TransitionTask;

/// <summary>
/// The five lifecycle commands, <c>POST /api/v1/tasks/{id}:start</c>, <c>:complete</c>, <c>:defer</c>, <c>:reopen</c>
/// and <c>:cancel</c> (AIP-136 custom methods), mapped the same way: no body, the actor from the token, the
/// <c>If-Match</c> header required (<c>428</c> without it, <c>412</c> when stale), a move the status does not allow a
/// <c>409</c>, and a move a rule about the task forbids the caller a <c>403</c>. Each publishes
/// <c>task-status-changed</c> (and <c>:complete</c> <c>task-completed</c>, <c>:start</c> of an unassigned task
/// <c>task-assigned</c>) in the same transaction (outbox).
/// </summary>
internal static class TaskTransitions
{
    /// <summary>Maps one lifecycle command.</summary>
    /// <param name="group">The <c>/tasks</c> group.</param>
    /// <param name="action">The action.</param>
    /// <param name="summary">The operation's summary.</param>
    /// <param name="description">The operation's description.</param>
    /// <param name="examples">The operation's examples.</param>
    /// <returns>The endpoint.</returns>
    public static RouteHandlerBuilder Map(
        IEndpointRouteBuilder group,
        CareTaskAction action,
        string summary,
        string description,
        Func<OpenApiOperation, OpenApiOperationTransformerContext, CancellationToken, Task> examples)
    {
        var name = action + "Task";
        var builder = group.MapPost($"/{{id:guid}}:{action.ToString().ToLowerInvariant()}", (
                [Description("The task id.")][NotEmptyGuid] Guid id,
                TaskCommandRunner runner,
                ICurrentActor currentActor,
                HttpContext httpContext,
                CancellationToken cancellationToken) => HandleAsync(id, action, name, runner, currentActor, httpContext, cancellationToken))
            .WithName(name)
            .WithSummary(summary)
            .WithDescription(description)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(examples);

        // Only these two narrow the permission with a rule about the task (CareTask.Start and CareTask.Complete).
        return action is CareTaskAction.Start or CareTaskAction.Complete
            ? builder.ProducesProblem(StatusCodes.Status403Forbidden)
            : builder;
    }

    private static async Task<Results<Ok<TaskResponse>, ProblemHttpResult>> HandleAsync(
        Guid id,
        CareTaskAction action,
        string name,
        TaskCommandRunner runner,
        ICurrentActor currentActor,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var actor = currentActor.GetRequiredActor().Subject;
        var result = await runner.RunAsync(
            id,
            name,
            httpContext.Request.CheckIfMatch,
            (task, now) => task.Apply(action, actor, now).Error,
            cancellationToken);
        return TaskCommandResponses.ToHttp(result, id, httpContext.Response);
    }
}

/// <summary>Maps <c>POST /api/v1/tasks/{id}:start</c>: Open → InProgress; an unassigned task is assigned to the caller.</summary>
internal sealed class StartTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => TaskTransitions.Map(
        group,
        CareTaskAction.Start,
        "Start a task",
        "Moves an open task to inProgress. An unassigned task is assigned to the caller; a task assigned to someone else "
        + "is a 403 until it is reassigned. A deferred task is reopened first. Requires If-Match with the task's ETag: 428 "
        + "without it, 412 when the task changed since it was read. Any other status is a 409.",
        TaskApiExamples.StartTask);
}

/// <summary>Maps <c>POST /api/v1/tasks/{id}:complete</c>: InProgress → Completed, by the assignee only.</summary>
internal sealed class CompleteTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => TaskTransitions.Map(
        group,
        CareTaskAction.Complete,
        "Complete a task",
        "Completes a task in progress, recording the caller and the time; only the assignee completes a task (403 for "
        + "anyone else). An open task is started first (409). Completing a missed-milestone follow-up reports the milestone "
        + "to care management. Requires If-Match with the task's ETag: 428 without it, 412 when the task changed.",
        TaskApiExamples.CompleteTask);
}

/// <summary>Maps <c>POST /api/v1/tasks/{id}:defer</c>: Open or InProgress → Deferred.</summary>
internal sealed class DeferTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => TaskTransitions.Map(
        group,
        CareTaskAction.Defer,
        "Defer a task",
        "Puts an open or in-progress task aside; it keeps its assignee and due date, and is reopened to work on it again. "
        + "Requires If-Match with the task's ETag: 428 without it, 412 when the task changed. Any other status is a 409.",
        TaskApiExamples.DeferTask);
}

/// <summary>Maps <c>POST /api/v1/tasks/{id}:reopen</c>: InProgress or Deferred → Open.</summary>
internal sealed class ReopenTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => TaskTransitions.Map(
        group,
        CareTaskAction.Reopen,
        "Reopen a task",
        "Puts an in-progress or deferred task back in the queue as open; it keeps its assignee. Completed and canceled "
        + "tasks stay closed (409). Requires If-Match with the task's ETag: 428 without it, 412 when the task changed.",
        TaskApiExamples.ReopenTask);
}

/// <summary>Maps <c>POST /api/v1/tasks/{id}:cancel</c>: Open, InProgress or Deferred → Canceled.</summary>
internal sealed class CancelTaskEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) => TaskTransitions.Map(
        group,
        CareTaskAction.Cancel,
        "Cancel a task",
        "Closes a task that is no longer needed, recording the caller and the time. Completed and canceled tasks are a "
        + "409. Requires If-Match with the task's ETag: 428 without it, 412 when the task changed since it was read.",
        TaskApiExamples.CancelTask);
}
