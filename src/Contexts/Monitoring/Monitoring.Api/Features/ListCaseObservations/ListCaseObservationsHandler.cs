using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;

namespace Monitoring.Api.Features.ListCaseObservations;

/// <summary>
/// Reads one page of a case's observations with keyset pagination: effective time, then id, both descending. The cursor
/// holds the last item's effective time and id, so the next page starts right after it without an offset; both orders,
/// with and without a code filter, have an index (<see cref="ObservationConfiguration"/>). The cursor is scoped to the
/// case, so a cursor of another case is refused. The filters are not part of the cursor: a client that changes them
/// starts again from the first page.
/// </summary>
internal sealed class ListCaseObservationsHandler(MonitoringDbContext db, CursorPaginator paginator)
{
    /// <summary>The prefix of the cursor scope; the case id completes it.</summary>
    public const string CursorScopePrefix = "monitoring.case-observations.";

    public async Task<PagedResponse<ObservationResponse>> HandleAsync(
        CaseObservationFilter filter,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<ObservationCursor>(cursor, pageSize, CursorScopePrefix + filter.CaseId.ToString("N"));

        var caseId = filter.CaseId;
        var observations = db.Observations.AsNoTracking().Where(observation => observation.CaseId == caseId);
        if (filter.Types.Count > 0)
        {
            var types = filter.Types;
            observations = observations.Where(observation => types.Contains(observation.Type));
        }

        if (filter.EffectiveFrom is { } from)
        {
            observations = observations.Where(observation => observation.EffectiveAt >= from);
        }

        if (filter.EffectiveBefore is { } before)
        {
            observations = observations.Where(observation => observation.EffectiveAt < before);
        }

        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC. PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var at = after.EffectiveAt.ToUniversalTime();
            var id = after.Id;
            observations = observations.Where(observation =>
                observation.EffectiveAt < at || (observation.EffectiveAt == at && observation.Id.CompareTo(id) < 0));
        }

        var rows = await observations
            .OrderByDescending(observation => observation.EffectiveAt)
            .ThenByDescending(observation => observation.Id)
            .Take(page.FetchSize)
            .ToListAsync(cancellationToken);

        return paginator.ToPage(
            rows.ConvertAll(ObservationResponse.From),
            page,
            item => new ObservationCursor(item.EffectiveAt, item.Id));
    }
}

/// <summary>The keyset of a case's observations: the last item's effective time and id.</summary>
/// <param name="EffectiveAt">The item's effective time.</param>
/// <param name="Id">The item's id.</param>
internal sealed record ObservationCursor(DateTimeOffset EffectiveAt, Guid Id);
