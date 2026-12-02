using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareBridge.BuildingBlocks.Api.Errors;

/// <summary>
/// RFC 9457 problem results for the errors an endpoint returns on purpose. They are written through
/// <see cref="IProblemDetailsService"/>, so they carry <c>traceId</c> and <c>instance</c> like every other error.
/// Validation errors come from the built-in Minimal API validation; unhandled exceptions from
/// <see cref="ApiExceptionHandler"/>.
/// </summary>
public static class ApiProblems
{
    /// <summary>A <c>404 Not Found</c> problem, for example when an aggregate does not exist.</summary>
    /// <param name="detail">A human-readable explanation that is safe to show to the client.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult NotFound(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status404NotFound);

    /// <summary>A <c>409 Conflict</c> problem, for example for an invalid state transition.</summary>
    /// <param name="detail">A human-readable explanation that is safe to show to the client.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status409Conflict);

    /// <summary>A <c>422 Unprocessable Content</c> problem, for a well-formed request the server will not process.</summary>
    /// <param name="detail">A human-readable explanation that is safe to show to the client.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult UnprocessableContent(string detail) =>
        TypedResults.Problem(detail: detail, statusCode: StatusCodes.Status422UnprocessableEntity);
}
