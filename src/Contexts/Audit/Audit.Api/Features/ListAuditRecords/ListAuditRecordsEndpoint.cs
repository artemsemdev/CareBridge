using System.ComponentModel;
using Audit.Api.Features.Shared;
using Audit.Api.Infrastructure.Persistence;
using Audit.Domain.Common;
using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Audit.Api.Features.ListAuditRecords;

/// <summary>
/// Maps <c>GET /api/v1/audit-records</c>: the audit log in pages (cursor pagination, API conventions section 7), the
/// most recent event first. Filter by case, actor, event type, subject and a range of occurrence times; the filters
/// combine with AND. A filter that is not valid is a <c>400</c> validation problem on that parameter.
/// </summary>
internal sealed class ListAuditRecordsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListAuditRecords")
            .WithSummary("List audit records")
            .WithDescription(
                "Returns audit records one page at a time, the most recent event first (occurredAt descending, then the "
                + "sequence number descending). Pass nextCursor as cursor for the next page. Filter by case, by actor, by "
                + "event type, by subject (subjectType, subjectId) and by a range of occurrence times (from and to both "
                + "included); the filters combine with AND, and a client that changes them starts again from the first "
                + "page. The list leaves out the payload and the hashes; get one record for them.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(AuditApiExamples.ListAuditRecords);

    private static async Task<Results<Ok<PagedResponse<AuditRecordSummary>>, ProblemHttpResult>> Handle(
        [Description("Only the records of this case.")] Guid? caseId,
        [Description("Only the records of events this user caused (the user's subject id).")] Guid? actorId,
        [Description("Only records of this event type, for example carebridge.monitoring.alert-raised.")] string? eventType,
        [Description("Only records about this kind of aggregate, for example alert or care-plan.")] string? subjectType,
        [Description("Only records about this aggregate.")] Guid? subjectId,
        [Description("Only events that occurred at or after this instant (RFC 3339, for example 2026-12-01T00:00:00Z).")] DateTimeOffset? from,
        [Description("Only events that occurred at or before this instant (RFC 3339). Must not be before from.")] DateTimeOffset? to,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListAuditRecordsHandler handler,
        CancellationToken cancellationToken) =>
        AuditRecordFilter.Create(caseId, actorId, eventType, from, to, subjectType, subjectId) switch
        {
            AuditRecordFilter filter => TypedResults.Ok(await handler.HandleAsync(filter, cursor, pageSize, cancellationToken)),
            DomainError error => AuditRecordQueries.ToProblem(error),
        };
}

/// <summary>
/// Reads one page of the audit log with keyset pagination: the occurrence time descending, then the sequence number
/// descending (unique, so it breaks every tie), which the indexes on <c>occurred_at</c> and on each filter serve. The
/// cursor holds the last item's occurrence time and sequence number; the filters are not part of it.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
internal sealed class ListAuditRecordsHandler(AuditDbContext db, CursorPaginator paginator)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "audit.records";

    public async Task<PagedResponse<AuditRecordSummary>> HandleAsync(
        AuditRecordFilter filter,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<AuditRecordCursor>(cursor, pageSize, CursorScope);

        var records = db.AuditRecords.Matching(filter);
        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC.
            var at = after.OccurredAt.ToUniversalTime();
            var sequence = after.Sequence;
            records = records.Where(record => record.OccurredAt < at || (record.OccurredAt == at && record.Sequence < sequence));
        }

        var rows = await records
            .AsNoTracking()
            .OrderByDescending(record => record.OccurredAt)
            .ThenByDescending(record => record.Sequence)
            .Take(page.FetchSize)
            .ToListAsync(cancellationToken);

        return paginator.ToPage(rows.ConvertAll(AuditRecordSummary.From), page, item => new AuditRecordCursor(item.OccurredAt, item.Sequence));
    }
}

/// <summary>The keyset of the audit list: the last item's occurrence time and sequence number.</summary>
/// <param name="OccurredAt">When the event occurred.</param>
/// <param name="Sequence">The sequence number.</param>
internal sealed record AuditRecordCursor(DateTimeOffset OccurredAt, long Sequence);
