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
/// <param name="OpenedAt">When the case was opened.</param>
/// <param name="StatusChangedAt">When the status last changed.</param>
internal sealed record CaseListItem(
    Guid Id,
    string PatientRef,
    string PrimaryDiagnosis,
    DateOnly DischargeDate,
    CaseStatus Status,
    DateTimeOffset OpenedAt,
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
/// Maps <c>GET /api/v1/cases</c>: the caseload in pages (cursor pagination, API conventions section 7), newest discharge
/// first unless <c>sort</c> names another order (<see cref="CaseListSort"/>). The id breaks ties in the sort's direction,
/// so every order is total and pages never overlap or skip; a cursor only continues the sort it was issued for.
/// Filters combine with AND: <c>status</c> (repeat it for several), <c>dischargedFrom</c> and <c>dischargedTo</c>
/// (inclusive) and <c>patientRef</c> (a prefix, such as <c>PT-0001</c>). A filter or sort that is not valid is a
/// <c>400</c> validation problem on that parameter.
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
                "Returns the caseload one page at a time, in the order sort names (default -dischargeDate: newest discharge "
                + "first). The id breaks ties in the same direction. Pass nextCursor as cursor, with the same sort, for the "
                + "next page; a cursor issued for another sort is refused. Filters combine with AND.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(CaseApiExamples.ListCases);

    private static async Task<Results<Ok<PagedResponse<CaseListItem>>, ProblemHttpResult>> Handle(
        [Description("Only cases in these statuses. Repeat the parameter for several: status=active&status=onHold.")] string[]? status,
        [Description("Only cases discharged on or after this date (yyyy-MM-dd).")] DateOnly? dischargedFrom,
        [Description("Only cases discharged on or before this date (yyyy-MM-dd).")] DateOnly? dischargedTo,
        [Description("Only cases whose patient reference starts with this prefix, for example PT-0001. Case-insensitive.")] string? patientRef,
        [Description(
            "The order: a field, ascending, or -field, descending; the id breaks ties in the same direction. "
            + "status follows the lifecycle (open, active, onHold, readmitted, closed), not the alphabet. "
            + "Default -dischargeDate, newest discharge first.")] string? sort,
        [Description("The nextCursor of the previous page, requested with the same sort. Omit it for the first page.")] string? cursor,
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

        var order = CaseListSort.Default;
        if (sort is not null && !CaseListSort.TryParse(sort, out order))
        {
            errors["sort"] = [$"A sort is one of: {string.Join(", ", CaseListSort.All.Select(value => value.Value))}."];
        }

        if (errors.Count > 0 || order is null)
        {
            return DomainProblems.Validation(errors);
        }

        var filter = new CaseListFilter([.. statuses.Distinct()], dischargedFrom, dischargedTo, prefix);
        return TypedResults.Ok(await handler.HandleAsync(filter, order, cursor, pageSize, cancellationToken));
    }

    [GeneratedRegex("^PT-[0-9]{0,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex PatientRefPrefix();
}
