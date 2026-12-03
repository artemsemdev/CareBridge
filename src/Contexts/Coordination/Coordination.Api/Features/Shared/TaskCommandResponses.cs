using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Errors;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// Maps a <see cref="TaskCommandResult"/> to the response of a task command: <c>200</c> with the task and its new
/// <c>ETag</c>, <c>404</c>, <c>428</c>, <c>412</c> with the current <c>ETag</c>, or the domain's <c>400</c>, <c>403</c> or
/// <c>409</c>.
/// </summary>
internal static class TaskCommandResponses
{
    /// <summary>The detail of a <c>428</c>.</summary>
    public const string PreconditionRequiredDetail = "Changing a task needs an If-Match header with the task's ETag.";

    /// <summary>Maps a result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="id">The task id.</param>
    /// <param name="response">The response, for the <c>ETag</c> header.</param>
    /// <returns>The HTTP result.</returns>
    public static Results<Ok<TaskResponse>, ProblemHttpResult> ToHttp(TaskCommandResult result, Guid id, HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        switch (result)
        {
            case TaskCommandResult.Changed changed:
                response.SetEntityTag(changed.Task.Etag);
                return TypedResults.Ok(changed.Task);
            case TaskCommandResult.NotFound:
                return ApiProblems.NotFound(NotFoundDetail(id));
            case TaskCommandResult.PreconditionRequired:
                return ApiProblems.PreconditionRequired(PreconditionRequiredDetail);
            case TaskCommandResult.Stale stale:
                response.SetEntityTag(stale.CurrentEntityTag);
                return ApiProblems.PreconditionFailed(StaleDetail(id));
            case TaskCommandResult.Refused refused:
                return DomainProblems.ToProblem(refused.Error);
            default:
                throw new InvalidOperationException($"Unexpected task command result {result.GetType().Name}.");
        }
    }

    /// <summary>The detail of a <c>404</c>.</summary>
    /// <param name="id">The task id.</param>
    /// <returns>The detail.</returns>
    public static string NotFoundDetail(Guid id) => $"Task {id} does not exist.";

    /// <summary>The detail of a <c>412</c>.</summary>
    /// <param name="id">The task id.</param>
    /// <returns>The detail.</returns>
    public static string StaleDetail(Guid id) =>
        $"Task {id} changed since the If-Match version was read. Read it again and repeat the change if it still applies.";
}
