using System.Diagnostics;
using CareBridge.BuildingBlocks.Api.Errors;
using Coordination.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Coordination.Api.Features.Shared;

/// <summary>
/// Maps a <see cref="DomainError"/> to its RFC 9457 problem, one status code per kind:
/// <see cref="DomainError.ValidationFailed"/> is a <c>400</c> validation problem with the field in <c>errors</c>;
/// <see cref="DomainError.InvalidTransition"/> and <see cref="DomainError.RuleViolated"/> are a <c>409</c>;
/// <see cref="DomainError.NotPermitted"/> is a <c>403</c>: the caller holds the permission, but a rule about this task
/// narrows it (ADR-018 §3). Tasks and appointments share it. The last two carry the rule's code in the <c>rule</c> extension. Every problem goes through the
/// problem details service, so it carries <c>traceId</c> and <c>instance</c>. The detail never echoes a rejected value.
/// </summary>
internal static class DomainProblems
{
    /// <summary>The problem extension that names the broken rule.</summary>
    public const string RuleExtension = "rule";

    /// <summary>Maps an error to its problem.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult ToProblem(DomainError error) => error switch
    {
        DomainError.ValidationFailed failed => Validation(new Dictionary<string, string[]> { [failed.Field] = [failed.Problem] }),
        DomainError.InvalidTransition invalid => ApiProblems.Conflict(Describe(invalid)),
        DomainError.RuleViolated violated => WithRule(ApiProblems.Conflict(violated.Problem), violated.Rule),
        DomainError.NotPermitted refused => WithRule(
            TypedResults.Problem(detail: refused.Problem, statusCode: StatusCodes.Status403Forbidden),
            refused.Rule),

        // DomainError is closed (a private constructor), but the compiler cannot see that for a record hierarchy.
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    /// <summary>A <c>400</c> validation problem.</summary>
    /// <param name="errors">The problems by field, in camelCase.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Validation(IDictionary<string, string[]> errors) =>
        TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });

    /// <summary>The sentence of a refused transition: the detail of its <c>409</c>.</summary>
    /// <param name="invalid">The error.</param>
    /// <returns>The sentence.</returns>
    public static string Describe(DomainError.InvalidTransition invalid)
    {
        ArgumentNullException.ThrowIfNull(invalid);

        return $"{invalid.Entity} {invalid.EntityId} is {invalid.From}; {Verb(invalid.Action)} is not allowed in that status.";
    }

    private static string Verb(string action) => action switch
    {
        "Start" => "starting it",
        "Complete" => "completing it",
        "Defer" => "deferring it",
        "Reopen" => "reopening it",
        "Cancel" => "canceling it",
        "Assign" => "assigning it",
        "Book" => "booking it",
        "MarkNoShow" => "marking it a no-show",
        _ => action,
    };

    private static ProblemHttpResult WithRule(ProblemHttpResult problem, string rule)
    {
        problem.ProblemDetails.Extensions[RuleExtension] = rule;
        return problem;
    }
}
