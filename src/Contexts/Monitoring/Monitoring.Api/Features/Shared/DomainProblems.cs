using System.Diagnostics;
using CareBridge.BuildingBlocks.Api.Errors;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Domain.Common;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Maps a <see cref="DomainError"/> to its RFC 9457 problem, one status code per kind:
/// <see cref="DomainError.ValidationFailed"/> is a <c>400</c> validation problem with the field in <c>errors</c>;
/// <see cref="DomainError.InvalidTransition"/> and <see cref="DomainError.RuleViolated"/> are a <c>409</c>, the latter
/// with the rule's code in the <c>rule</c> extension. Every problem goes through the problem details service, so it
/// carries <c>traceId</c> and <c>instance</c>. The detail never echoes a rejected value.
/// </summary>
internal static class DomainProblems
{
    /// <summary>The problem extension that names the broken rule of a <see cref="DomainError.RuleViolated"/>.</summary>
    public const string RuleExtension = "rule";

    /// <summary>Maps an error to its problem.</summary>
    /// <param name="error">The error.</param>
    /// <param name="fieldPrefix">The prefix of the field, such as <c>items[3].</c> for an item of a batch.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult ToProblem(DomainError error, string fieldPrefix = "") => error switch
    {
        DomainError.ValidationFailed failed => Validation(new Dictionary<string, string[]> { [fieldPrefix + failed.Field] = [failed.Problem] }),
        DomainError.InvalidTransition invalid => ApiProblems.Conflict(Describe(invalid)),
        DomainError.RuleViolated violated => Conflict(violated),

        // DomainError is closed (a private constructor), but the compiler cannot see that for a record hierarchy.
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    /// <summary>A <c>400</c> validation problem.</summary>
    /// <param name="errors">The problems by field, in camelCase.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Validation(IDictionary<string, string[]> errors) =>
        TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });

    /// <summary>The sentence of a refused transition: the detail of its <c>409</c>, and of a refused item of a batch.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The sentence.</returns>
    public static string Describe(DomainError error) => error switch
    {
        DomainError.InvalidTransition invalid =>
            $"{invalid.Entity} {invalid.EntityId} is {invalid.From}; {Verb(invalid.Action)} is not allowed in that status.",
        DomainError.RuleViolated violated => violated.Problem,
        DomainError.ValidationFailed failed => failed.Problem,
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    private static string Verb(string action) => action switch
    {
        "Acknowledge" => "acknowledging it",
        "Resolve" => "resolving it",
        "Escalate" => "escalating it",
        _ => action,
    };

    private static ProblemHttpResult Conflict(DomainError.RuleViolated violated)
    {
        var problem = ApiProblems.Conflict(violated.Problem);
        problem.ProblemDetails.Extensions[RuleExtension] = violated.Rule;
        return problem;
    }
}
