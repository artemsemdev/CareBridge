using CareBridge.BuildingBlocks.Api.Pagination;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Domain.Cases;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.ListCases;

/// <summary>
/// Reads one page of the case list with keyset pagination in the requested <see cref="CaseListSort"/>: the sort column,
/// then the id, both in the sort's direction. The cursor holds the sort and the last item's sort value and id, so the
/// next page starts right after it without an offset, and a cursor issued for another sort is refused. Each order has
/// an index (<see cref="CaseConfiguration"/>). The filters are not part of the cursor: a client that changes them starts
/// again from the first page.
/// </summary>
internal sealed class ListCasesHandler(CareManagementDbContext db, CursorPaginator paginator)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "care-management.cases";

    public async Task<PagedResponse<CaseListItem>> HandleAsync(
        CaseListFilter filter,
        CaseListSort sort,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(sort);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<CaseListCursor>(cursor, pageSize, CursorScope);
        var after = page is { HasCursor: true, After: { } key } ? CheckCursor(key, sort) : null;

        var cases = db.Cases.AsNoTracking();
        if (filter.Statuses.Count > 0)
        {
            var statuses = filter.Statuses;
            cases = cases.Where(@case => statuses.Contains(@case.Status));
        }

        if (filter.DischargedFrom is { } from)
        {
            cases = cases.Where(@case => @case.DischargeDate.Value >= from);
        }

        if (filter.DischargedTo is { } to)
        {
            cases = cases.Where(@case => @case.DischargeDate.Value <= to);
        }

        if (filter.PatientRefPrefix is { } prefix)
        {
            cases = cases.Where(@case => @case.PatientRef.Value.StartsWith(prefix));
        }

        var rows = await Order(cases, sort, after)
            .Take(page.FetchSize)
            .Select(@case => new CaseListItem(
                @case.Id,
                @case.PatientRef.Value,
                @case.PrimaryDiagnosis.Value,
                @case.DischargeDate.Value,
                @case.Status,
                @case.OpenedAt,
                @case.StatusChangedAt))
            .ToListAsync(cancellationToken);

        return paginator.ToPage(rows, page, item => CaseListCursor.After(item, sort));
    }

    /// <summary>Checks that a decoded cursor belongs to the requested sort and holds its value.</summary>
    private static CaseListCursor CheckCursor(CaseListCursor cursor, CaseListSort sort)
    {
        if (!string.Equals(cursor.Sort, sort.Value, StringComparison.Ordinal))
        {
            throw new InvalidPageRequestException(
                CursorPaginator.CursorParameter,
                "The cursor belongs to another sort order. Start again from the first page, without a cursor.");
        }

        var hasValue = sort.Key switch
        {
            CaseSortKey.DischargeDate => cursor.DischargeDate is not null,
            CaseSortKey.OpenedAt => cursor.OpenedAt is not null,
            CaseSortKey.Status => cursor.StatusRank is not null,
            _ => false,
        };
        return hasValue ? cursor : throw new InvalidPageRequestException(CursorPaginator.CursorParameter, "The cursor is invalid.");
    }

    /// <summary>
    /// Orders the cases by the sort column, then the id, in the sort's direction, starting after the cursor's position.
    /// PostgreSQL compares uuids bytewise, which <see cref="Guid.CompareTo(Guid)"/> translates to.
    /// </summary>
    private static IQueryable<Case> Order(IQueryable<Case> cases, CaseListSort sort, CaseListCursor? after)
    {
        var descending = sort.Descending;
        var id = after?.Id ?? Guid.Empty;
        switch (sort.Key)
        {
            case CaseSortKey.DischargeDate:
                if (after?.DischargeDate is { } date)
                {
                    cases = descending
                        ? cases.Where(@case => @case.DischargeDate.Value < date || (@case.DischargeDate.Value == date && @case.Id.CompareTo(id) < 0))
                        : cases.Where(@case => @case.DischargeDate.Value > date || (@case.DischargeDate.Value == date && @case.Id.CompareTo(id) > 0));
                }

                return descending
                    ? cases.OrderByDescending(@case => @case.DischargeDate.Value).ThenByDescending(@case => @case.Id)
                    : cases.OrderBy(@case => @case.DischargeDate.Value).ThenBy(@case => @case.Id);

            case CaseSortKey.OpenedAt:
                if (after?.OpenedAt is { } openedAt)
                {
                    // timestamptz parameters must be UTC.
                    var at = openedAt.ToUniversalTime();
                    cases = descending
                        ? cases.Where(@case => @case.OpenedAt < at || (@case.OpenedAt == at && @case.Id.CompareTo(id) < 0))
                        : cases.Where(@case => @case.OpenedAt > at || (@case.OpenedAt == at && @case.Id.CompareTo(id) > 0));
                }

                return descending
                    ? cases.OrderByDescending(@case => @case.OpenedAt).ThenByDescending(@case => @case.Id)
                    : cases.OrderBy(@case => @case.OpenedAt).ThenBy(@case => @case.Id);

            case CaseSortKey.Status:
                if (after?.StatusRank is { } rank)
                {
                    cases = descending
                        ? cases.Where(@case => EF.Property<int>(@case, CaseConfiguration.StatusRankProperty) < rank
                            || (EF.Property<int>(@case, CaseConfiguration.StatusRankProperty) == rank && @case.Id.CompareTo(id) < 0))
                        : cases.Where(@case => EF.Property<int>(@case, CaseConfiguration.StatusRankProperty) > rank
                            || (EF.Property<int>(@case, CaseConfiguration.StatusRankProperty) == rank && @case.Id.CompareTo(id) > 0));
                }

                return descending
                    ? cases.OrderByDescending(@case => EF.Property<int>(@case, CaseConfiguration.StatusRankProperty)).ThenByDescending(@case => @case.Id)
                    : cases.OrderBy(@case => EF.Property<int>(@case, CaseConfiguration.StatusRankProperty)).ThenBy(@case => @case.Id);

            default:
                throw new ArgumentOutOfRangeException(nameof(sort), sort.Key, "Unknown sort key.");
        }
    }
}

/// <summary>
/// The keyset of the case list: the sort it was issued for and the last item's position in that order, its sort value
/// (only the one of the sort's column is set) and its id.
/// </summary>
/// <param name="Sort">The <c>sort</c> value, for example <c>-dischargeDate</c>.</param>
/// <param name="Id">The item's id.</param>
/// <param name="DischargeDate">The item's discharge date, for a discharge date sort.</param>
/// <param name="OpenedAt">When the item was opened, for an opened-at sort.</param>
/// <param name="StatusRank">The rank of the item's status in <see cref="CaseListSort.StatusOrder"/>, for a status sort.</param>
internal sealed record CaseListCursor(
    string Sort,
    Guid Id,
    DateOnly? DischargeDate = null,
    DateTimeOffset? OpenedAt = null,
    int? StatusRank = null)
{
    /// <summary>The cursor that continues after an item.</summary>
    /// <param name="item">The last item of the page.</param>
    /// <param name="sort">The sort.</param>
    /// <returns>The cursor key.</returns>
    public static CaseListCursor After(CaseListItem item, CaseListSort sort) => sort.Key switch
    {
        CaseSortKey.DischargeDate => new(sort.Value, item.Id, DischargeDate: item.DischargeDate),
        CaseSortKey.OpenedAt => new(sort.Value, item.Id, OpenedAt: item.OpenedAt),
        CaseSortKey.Status => new(sort.Value, item.Id, StatusRank: CaseListSort.StatusRank(item.Status)),
        _ => throw new ArgumentOutOfRangeException(nameof(sort), sort.Key, "Unknown sort key."),
    };
}
