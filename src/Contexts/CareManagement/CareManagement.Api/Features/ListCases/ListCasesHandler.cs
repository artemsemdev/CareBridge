using CareBridge.BuildingBlocks.Api.Pagination;
using CareManagement.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Features.ListCases;

/// <summary>
/// Reads one page of the case list with keyset pagination: discharge date descending, then id descending. The cursor
/// holds the last item's discharge date and id, so the next page starts right after it without an offset, and the
/// indexes <c>ix_cases_discharge_date_id</c> and <c>ix_cases_status_discharge_date_id</c> serve the order. The filters
/// are not part of the cursor: a client that changes them starts again from the first page.
/// </summary>
internal sealed class ListCasesHandler(CareManagementDbContext db, CursorPaginator paginator)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "care-management.cases";

    public async Task<PagedResponse<CaseListItem>> HandleAsync(
        CaseListFilter filter,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<CaseListCursor>(cursor, pageSize, CursorScope);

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

        if (page is { HasCursor: true, After: { } after })
        {
            cases = cases.Where(@case => @case.DischargeDate.Value < after.DischargeDate
                || (@case.DischargeDate.Value == after.DischargeDate && @case.Id.CompareTo(after.Id) < 0));
        }

        var rows = await cases
            .OrderByDescending(@case => @case.DischargeDate.Value)
            .ThenByDescending(@case => @case.Id)
            .Take(page.FetchSize)
            .Select(@case => new CaseListItem(
                @case.Id,
                @case.PatientRef.Value,
                @case.PrimaryDiagnosis.Value,
                @case.DischargeDate.Value,
                @case.Status,
                @case.StatusChangedAt))
            .ToListAsync(cancellationToken);

        return paginator.ToPage(rows, page, item => new CaseListCursor(item.DischargeDate, item.Id));
    }
}

/// <summary>The keyset of the case list: the last item's position in the order.</summary>
/// <param name="DischargeDate">Its discharge date.</param>
/// <param name="Id">Its id.</param>
internal sealed record CaseListCursor(DateOnly DischargeDate, Guid Id);
