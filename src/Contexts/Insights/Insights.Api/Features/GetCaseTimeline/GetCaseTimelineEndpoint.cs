using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using Insights.Api.Features.Shared;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Projections;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Features.GetCaseTimeline;

/// <summary>
/// Maps <c>GET /api/v1/insights/cases/{caseId}/timeline</c>: a case's events in pages, the newest first (the timeline tab,
/// #88), optionally only some categories. Each entry is PHI-free: a category, the event's type and time, a summary built
/// from codes and statuses, and the ids of what it is about.
/// </summary>
internal sealed class GetCaseTimelineEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/cases/{caseId:guid}/timeline", Handle)
            .WithName("GetCaseTimeline")
            .WithSummary("Get a case's timeline")
            .WithDescription(
                "Returns a case's events one page at a time, the newest first; the event id breaks ties. category can be "
                + "repeated and matches any of its values. Pass nextCursor as cursor for the next page; a client that changes "
                + "the categories starts again from the first page. A case insights has no events for has an empty timeline. "
                + "Summaries carry codes, statuses and dates only, never clinical values or personal data.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(InsightsApiExamples.GetCaseTimeline);

    private static async Task<Results<Ok<PagedResponse<TimelineEntry>>, ProblemHttpResult>> Handle(
        [Description("The case.")] Guid caseId,
        [Description("Only entries of these categories: case, carePlan, observation, alert, task, appointment, notification. Repeat the parameter for several: category=alert&category=task.")] string[]? category,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        GetCaseTimelineHandler handler,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var categories = QueryParameters.Members<TimelineCategory>(category, "category", errors);
        if (caseId == Guid.Empty)
        {
            errors["caseId"] = ["The caseId must not be the empty GUID."];
        }

        if (errors.Count > 0)
        {
            return QueryParameters.Validation(errors);
        }

        return TypedResults.Ok(await handler.HandleAsync(caseId, categories, cursor, pageSize, cancellationToken));
    }
}

/// <summary>
/// Reads one page of a case's timeline with keyset pagination: occurred time descending, then event id descending, which
/// the index <c>ix_case_timeline_case</c> (case, occurred_at desc, event_id desc) serves. The cursor holds the last
/// entry's time and event id and is scoped to the case; the category filter is not part of it.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
internal sealed class GetCaseTimelineHandler(InsightsDbContext db, CursorPaginator paginator)
{
    /// <summary>The cursor scope of a case's timeline: a cursor of another case or listing is refused.</summary>
    /// <param name="caseId">The case.</param>
    /// <returns>The scope.</returns>
    public static string CursorScope(Guid caseId) => $"insights.timeline.{caseId:N}";

    public async Task<PagedResponse<TimelineEntry>> HandleAsync(
        Guid caseId,
        IReadOnlyList<TimelineCategory> categories,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<TimelineCursor>(cursor, pageSize, CursorScope(caseId));

        var entries = db.Timeline.AsNoTracking().Where(entry => entry.CaseId == caseId);
        if (categories.Count > 0)
        {
            entries = entries.Where(entry => categories.Contains(entry.Category));
        }

        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC. PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var at = after.OccurredAt.ToUniversalTime();
            var id = after.EventId;
            entries = entries.Where(entry => entry.OccurredAt < at || (entry.OccurredAt == at && entry.EventId.CompareTo(id) < 0));
        }

        var rows = await entries
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.EventId)
            .Take(page.FetchSize)
            .ToListAsync(cancellationToken);

        return paginator.ToPage(rows, page, entry => new TimelineCursor(entry.OccurredAt, entry.EventId));
    }
}

/// <summary>The keyset of the timeline order: the last entry's time and event id.</summary>
/// <param name="OccurredAt">When the event happened.</param>
/// <param name="EventId">The event's id.</param>
internal sealed record TimelineCursor(DateTimeOffset OccurredAt, Guid EventId);
