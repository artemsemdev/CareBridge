using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Domain.Common;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Maps a <see cref="DomainError"/> to its RFC 9457 problem: <see cref="DomainError.ValidationFailed"/> is a <c>400</c>
/// validation problem with the field in <c>errors</c>. Every problem goes through the problem details service, so it
/// carries <c>traceId</c> and <c>instance</c>. The detail never echoes a rejected value.
/// </summary>
internal static class DomainProblems
{
    /// <summary>Maps an error to its problem.</summary>
    /// <param name="error">The error.</param>
    /// <param name="fieldPrefix">The prefix of the field, such as <c>items[3].</c> for an item of a batch.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult ToProblem(DomainError error, string fieldPrefix = "") => error switch
    {
        DomainError.ValidationFailed failed => Validation(new Dictionary<string, string[]> { [fieldPrefix + failed.Field] = [failed.Problem] }),

        // DomainError is closed (a private constructor), but the compiler cannot see that for a record hierarchy.
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    /// <summary>A <c>400</c> validation problem.</summary>
    /// <param name="errors">The problems by field, in camelCase.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Validation(IDictionary<string, string[]> errors) =>
        TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });
}
