using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Errors;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Maps an <see cref="AlertCommandResult"/> to the response of <c>:acknowledge</c> and <c>:resolve</c>: <c>200</c> with
/// the alert and its new <c>ETag</c>, <c>404</c>, <c>428</c>, <c>412</c> with the current <c>ETag</c>, or <c>409</c>.
/// </summary>
internal static class AlertCommandResponses
{
    /// <summary>Maps a result.</summary>
    /// <param name="result">The result.</param>
    /// <param name="id">The alert id.</param>
    /// <param name="response">The response, for the <c>ETag</c> header.</param>
    /// <returns>The HTTP result.</returns>
    public static Results<Ok<AlertResponse>, ProblemHttpResult> ToHttp(AlertCommandResult result, Guid id, HttpResponse response)
    {
        switch (result)
        {
            case AlertCommandResult.Changed changed:
                response.SetEntityTag(changed.Alert.Etag);
                return TypedResults.Ok(changed.Alert);
            case AlertCommandResult.NotFound:
                return ApiProblems.NotFound($"Alert {id} does not exist.");
            case AlertCommandResult.PreconditionRequired:
                return ApiProblems.PreconditionRequired("Changing an alert needs an If-Match header with the alert's ETag.");
            case AlertCommandResult.Stale stale:
                response.SetEntityTag(stale.CurrentEntityTag);
                return ApiProblems.PreconditionFailed(
                    $"Alert {id} changed since the If-Match version was read. Read it again and repeat the change if it still applies.");
            case AlertCommandResult.Refused refused:
                return DomainProblems.ToProblem(refused.Error);
            default:
                throw new InvalidOperationException($"Unexpected alert command result {result.GetType().Name}.");
        }
    }
}
