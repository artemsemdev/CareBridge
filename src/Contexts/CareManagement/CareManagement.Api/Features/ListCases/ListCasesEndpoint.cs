using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.Cases;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.ListCases;

/// <summary>One case in the list: the case without its care plan.</summary>
/// <param name="Id">The case id.</param>
/// <param name="PatientRef">The synthetic patient reference.</param>
/// <param name="PrimaryDiagnosis">The primary diagnosis, an ICD-10-CM code.</param>
/// <param name="DischargeDate">The discharge date.</param>
/// <param name="Status">Where follow-up stands.</param>
/// <param name="StatusChangedAt">When the status last changed.</param>
internal sealed record CaseListItem(
    Guid Id,
    string PatientRef,
    string PrimaryDiagnosis,
    DateOnly DischargeDate,
    CaseStatus Status,
    DateTimeOffset StatusChangedAt);

/// <summary>The validated filters of the list.</summary>
/// <param name="Statuses">The statuses to include; empty for all.</param>
/// <param name="DischargedFrom">The earliest discharge date, inclusive.</param>
/// <param name="DischargedTo">The latest discharge date, inclusive.</param>
/// <param name="PatientRefPrefix">The normalized prefix of the patient reference.</param>
internal sealed record CaseListFilter(
    IReadOnlyList<CaseStatus> Statuses,
    DateOnly? DischargedFrom,
    DateOnly? DischargedTo,
    string? PatientRefPrefix);

/// <summary>
/// Maps <c>GET /api/v1/cases</c>: the caseload, newest discharge first, in pages (cursor pagination, API conventions
/// section 7). The order is discharge date descending, then id descending, a total order, so pages never overlap or skip.
/// Filters combine with AND: <c>status</c> (repeat it for several), <c>dischargedFrom</c> and <c>dischargedTo</c>
/// (inclusive) and <c>patientRef</c> (a prefix, such as <c>PT-0001</c>). A filter that is not valid is a <c>400</c>
/// validation problem on that parameter.
/// </summary>
internal sealed partial class ListCasesEndpoint : IEndpoint
{
    /// <summary>The status names the <c>status</c> parameter accepts: the JSON names of <see cref="CaseStatus"/>.</summary>
    public static readonly IReadOnlyDictionary<string, CaseStatus> StatusNames =
        Enum.GetValues<CaseStatus>().ToDictionary(status => JsonNamingPolicy.CamelCase.ConvertName(status.ToString()), StringComparer.Ordinal);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListCases")
            .WithSummary("List cases")
            .WithDescription(
                "Returns the caseload newest discharge first (discharge date descending, then id descending), one page at a "
                + "time: pass nextCursor as cursor for the next page. Filters combine with AND.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(CaseApiExamples.ListCases);

    private static async Task<Results<Ok<PagedResponse<CaseListItem>>, ProblemHttpResult>> Handle(
        [Description("Only cases in these statuses. Repeat the parameter for several: status=active&status=onHold.")] string[]? status,
        [Description("Only cases discharged on or after this date (yyyy-MM-dd).")] DateOnly? dischargedFrom,
        [Description("Only cases discharged on or before this date (yyyy-MM-dd).")] DateOnly? dischargedTo,
        [Description("Only cases whose patient reference starts with this prefix, for example PT-0001. Case-insensitive.")] string? patientRef,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListCasesHandler handler,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var statuses = new List<CaseStatus>();
        foreach (var name in status ?? [])
        {
            if (StatusNames.TryGetValue(name, out var parsed))
            {
                statuses.Add(parsed);
            }
            else
            {
                errors["status"] = [$"A status is one of: {string.Join(", ", StatusNames.Keys)}."];
            }
        }

        if (dischargedFrom > dischargedTo)
        {
            errors["dischargedTo"] = ["dischargedTo must not be before dischargedFrom."];
        }

        var prefix = patientRef?.Trim().ToUpperInvariant();
        if (prefix is not null && !PatientRefPrefix().IsMatch(prefix))
        {
            errors["patientRef"] = ["A patient reference search is the start of a reference: PT- followed by up to 10 digits."];
        }

        if (errors.Count > 0)
        {
            return DomainProblems.Validation(errors);
        }

        var filter = new CaseListFilter([.. statuses.Distinct()], dischargedFrom, dischargedTo, prefix);
        return TypedResults.Ok(await handler.HandleAsync(filter, cursor, pageSize, cancellationToken));
    }

    [GeneratedRegex("^PT-[0-9]{0,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex PatientRefPrefix();
}
