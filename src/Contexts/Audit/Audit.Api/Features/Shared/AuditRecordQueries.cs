using System.Diagnostics;
using Audit.Domain.Common;
using Audit.Domain.Records;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Audit.Api.Features.Shared;

/// <summary>The auditor's filters in SQL, and the problem details of a filter the domain refuses.</summary>
internal static class AuditRecordQueries
{
    /// <summary>Applies a filter: the same criteria as <see cref="AuditRecordFilter.Matches"/>, translated by EF Core.</summary>
    /// <param name="records">The records.</param>
    /// <param name="filter">The filter.</param>
    /// <returns>The matching records.</returns>
    public static IQueryable<AuditRecord> Matching(this IQueryable<AuditRecord> records, AuditRecordFilter filter)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(filter);

        if (filter.CaseId is { } caseId)
        {
            records = records.Where(record => record.CaseId == caseId);
        }

        if (filter.ActorUserId is { } actorId)
        {
            records = records.Where(record => record.ActorUserId == actorId);
        }

        if (filter.EventType is { } eventType)
        {
            records = records.Where(record => record.EventType == eventType);
        }

        if (filter.SubjectType is { } subjectType)
        {
            records = records.Where(record => record.SubjectType == subjectType);
        }

        if (filter.SubjectId is { } subjectId)
        {
            records = records.Where(record => record.SubjectId == subjectId);
        }

        if (filter.From is { } from)
        {
            records = records.Where(record => record.OccurredAt >= from);
        }

        if (filter.To is { } to)
        {
            records = records.Where(record => record.OccurredAt <= to);
        }

        return records;
    }

    /// <summary>A <c>400</c> validation problem for a refused input, with the parameter in <c>errors</c>.</summary>
    /// <param name="error">The domain's refusal.</param>
    /// <returns>The problem.</returns>
    public static ProblemHttpResult ToProblem(DomainError error) => error switch
    {
        DomainError.ValidationFailed failed => TypedResults.Problem(new HttpValidationProblemDetails(
            new Dictionary<string, string[]>(StringComparer.Ordinal) { [failed.Field] = [Sentence(failed)] })
        {
            Status = StatusCodes.Status400BadRequest,
        }),

        // DomainError is closed (a private constructor), but the compiler cannot see that for a record hierarchy.
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    /// <summary>The sentence of a validation failure, for example "The caseId must not be the empty uuid.".</summary>
    /// <param name="failed">The failure.</param>
    /// <returns>The sentence.</returns>
    public static string Sentence(DomainError.ValidationFailed failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return $"The {failed.Field} {failed.Problem}.";
    }
}
