using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Api.Validation;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Features.ListCaseObservations;

/// <summary>The validated filters of a case's observations.</summary>
/// <param name="CaseId">The case.</param>
/// <param name="Types">The observation types to include; empty for all.</param>
/// <param name="EffectiveFrom">The earliest effective time, inclusive, in UTC.</param>
/// <param name="EffectiveBefore">The effective time to stop before, exclusive, in UTC.</param>
internal sealed record CaseObservationFilter(
    Guid CaseId,
    IReadOnlyList<ObservationType> Types,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveBefore);

/// <summary>
/// Maps <c>GET /api/v1/cases/{caseId}/observations</c>: a case's readings in pages (cursor pagination, API conventions
/// section 7), newest effective time first, the id breaking ties. Filters combine with AND: <c>code</c> (repeat it for
/// several), <c>effectiveFrom</c> (inclusive) and <c>effectiveBefore</c> (exclusive), so consecutive windows neither
/// overlap nor leave a gap. A case without readings, or one monitoring has never heard of, has an empty first page. A
/// filter that is not valid is a <c>400</c> validation problem on that parameter.
/// </summary>
internal sealed class ListCaseObservationsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListCaseObservations")
            .WithSummary("List a case's observations")
            .WithDescription(
                "Returns a case's readings one page at a time, newest effective time first; the id breaks ties. Pass "
                + "nextCursor as cursor, with the same case, for the next page. Filters combine with AND; a client that "
                + "changes them starts again from the first page.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(ObservationApiExamples.ListCaseObservations);

    private static async Task<Results<Ok<PagedResponse<ObservationResponse>>, ProblemHttpResult>> Handle(
        [Description("The case id.")][NotEmptyGuid] Guid caseId,
        [Description("Only readings of these LOINC codes. Repeat the parameter for several: code=8480-6&code=8462-4.")] string[]? code,
        [Description("Only readings taken at or after this time (ISO 8601, with an offset).")] DateTimeOffset? effectiveFrom,
        [Description("Only readings taken before this time (ISO 8601, with an offset).")] DateTimeOffset? effectiveBefore,
        [Description("The nextCursor of the previous page of the same case. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListCaseObservationsHandler handler,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var types = new List<ObservationType>();
        foreach (var value in code ?? [])
        {
            switch (ObservationType.FromCode(value))
            {
                case ObservationType type:
                    types.Add(type);
                    break;
                case DomainError.ValidationFailed failed:
                    errors["code"] = [failed.Problem];
                    break;
            }
        }

        if (effectiveFrom >= effectiveBefore)
        {
            errors["effectiveBefore"] = ["effectiveBefore must be after effectiveFrom."];
        }

        if (errors.Count > 0)
        {
            return DomainProblems.Validation(errors);
        }

        var filter = new CaseObservationFilter(
            caseId,
            [.. types.Distinct()],
            effectiveFrom?.ToUniversalTime(),
            effectiveBefore?.ToUniversalTime());
        return TypedResults.Ok(await handler.HandleAsync(filter, cursor, pageSize, cancellationToken));
    }
}
