using System.ComponentModel;
using System.Text.Json;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.AspNetCore.Http.HttpResults;
using Monitoring.Api.Features.Shared;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Rules;

namespace Monitoring.Api.Features.ListAlerts;

/// <summary>The validated filters of the alert list; an empty list means no filter on that field.</summary>
/// <param name="Statuses">The statuses to include.</param>
/// <param name="Severities">The severities to include.</param>
/// <param name="Types">The alert types to include.</param>
/// <param name="CaseId">The case, or <see langword="null"/> for every case.</param>
/// <param name="Escalated">Only escalated (<see langword="true"/>) or only not escalated alerts.</param>
internal sealed record AlertListFilter(
    IReadOnlyList<AlertStatus> Statuses,
    IReadOnlyList<Severity> Severities,
    IReadOnlyList<AlertType> Types,
    Guid? CaseId,
    bool? Escalated);

/// <summary>
/// Maps <c>GET /api/v1/alerts</c>: the triage queue in pages (cursor pagination, API conventions section 7), in triage
/// order: the most severe first, then the oldest raised, the id breaking ties. Filters combine with AND, and the
/// repeatable ones (<c>status</c>, <c>severity</c>, <c>type</c>) with OR among their values. Every item carries its
/// <c>etag</c>, so a client can acknowledge straight from the list (<c>POST /api/v1/alerts:batchAcknowledge</c>). A filter
/// that is not valid is a <c>400</c> validation problem on that parameter.
/// </summary>
internal sealed class ListAlertsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListAlerts")
            .WithSummary("List alerts")
            .WithDescription(
                "Returns alerts one page at a time in triage order: the most severe first, then the oldest raised; the id "
                + "breaks ties. Pass nextCursor as cursor for the next page. Filters combine with AND; status, severity "
                + "and type can be repeated and match any of their values. A client that changes the filters starts "
                + "again from the first page.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(AlertApiExamples.ListAlerts);

    private static async Task<Results<Ok<PagedResponse<AlertResponse>>, ProblemHttpResult>> Handle(
        [Description("Only alerts in these statuses: open, acknowledged, resolved. Repeat the parameter for several: status=open&status=acknowledged.")] string[]? status,
        [Description("Only alerts of these severities: low, medium, high, critical. Repeat the parameter for several.")] string[]? severity,
        [Description("Only alerts of these types: threshold, trend, missedMilestone. Repeat the parameter for several.")] string[]? type,
        [Description("Only the alerts of this case.")] Guid? caseId,
        [Description("true for escalated alerts only (critical alerts nobody acknowledged within the SLA), false for the others.")] bool? escalated,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListAlertsHandler handler,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var statuses = Parse<AlertStatus>(status, "status", errors);
        var severities = Parse<Severity>(severity, "severity", errors);
        var types = Parse<AlertType>(type, "type", errors);
        if (caseId == Guid.Empty)
        {
            errors["caseId"] = ["The caseId must not be the empty GUID."];
        }

        if (errors.Count > 0)
        {
            return DomainProblems.Validation(errors);
        }

        var filter = new AlertListFilter(statuses, severities, types, caseId, escalated);
        return TypedResults.Ok(await handler.HandleAsync(filter, cursor, pageSize, cancellationToken));
    }

    /// <summary>
    /// Parses the camelCase names of an enum, exactly as the API writes them; a number or another spelling is an error on
    /// the parameter.
    /// </summary>
    internal static List<TEnum> Parse<TEnum>(string[]? values, string parameter, Dictionary<string, string[]> errors)
        where TEnum : struct, Enum
    {
        var names = Enum.GetValues<TEnum>().ToDictionary(value => JsonNamingPolicy.CamelCase.ConvertName(value.ToString()), StringComparer.Ordinal);
        var parsed = new List<TEnum>();
        foreach (var value in values ?? [])
        {
            if (value is not null && names.TryGetValue(value, out var member))
            {
                if (!parsed.Contains(member))
                {
                    parsed.Add(member);
                }
            }
            else
            {
                errors[parameter] = [$"The {parameter} must be one of: {string.Join(", ", names.Keys)}."];
            }
        }

        return parsed;
    }
}
