using System.Diagnostics;
using CareBridge.BuildingBlocks.Api.Errors;
using CareManagement.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.Shared;

/// <summary>
/// Maps a <see cref="DomainError"/> to its RFC 9457 problem, one status code per kind (CareManagement README, "Results
/// and errors"): <see cref="DomainError.ValidationFailed"/> 400 with the field in <c>errors</c>,
/// <see cref="DomainError.InvalidTransition"/> and <see cref="DomainError.RuleViolated"/> 409,
/// <see cref="DomainError.NotFound"/> 404. Every problem goes through the problem details service, so it carries
/// <c>traceId</c> and <c>instance</c>. The detail never echoes a rejected value.
/// </summary>
internal static class DomainProblems
{
    /// <summary>The problem extension that names the broken rule of a <see cref="DomainError.RuleViolated"/>.</summary>
    public const string RuleExtension = "rule";

    /// <summary>Maps an error to its problem.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult ToProblem(DomainError error) => error switch
    {
        DomainError.ValidationFailed failed => Validation(failed.Field, failed.Problem),
        DomainError.InvalidTransition invalid => ApiProblems.Conflict(
            $"{invalid.Entity} {invalid.EntityId} is {invalid.From}; {invalid.Action} is not allowed in that status."),
        DomainError.RuleViolated violated => Conflict(violated),
        DomainError.NotFound notFound => ApiProblems.NotFound($"{notFound.Entity} {notFound.EntityId} does not exist."),

        // DomainError is closed (a private constructor), but the compiler cannot see that for a record hierarchy.
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    /// <summary>A <c>400</c> validation problem for one field.</summary>
    /// <param name="field">The field, in camelCase.</param>
    /// <param name="problem">What is wrong with it.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Validation(string field, string problem) =>
        Validation(new Dictionary<string, string[]> { [field] = [problem] });

    /// <summary>A <c>400</c> validation problem.</summary>
    /// <param name="errors">The problems by field, in camelCase.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Validation(IDictionary<string, string[]> errors) =>
        TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });

    private static ProblemHttpResult Conflict(DomainError.RuleViolated violated)
    {
        var problem = ApiProblems.Conflict(violated.Problem);
        problem.ProblemDetails.Extensions[RuleExtension] = violated.Rule;
        return problem;
    }
}
