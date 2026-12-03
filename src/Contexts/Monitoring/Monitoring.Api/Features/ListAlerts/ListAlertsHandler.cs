using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Data.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Alerts;

namespace Monitoring.Api.Features.ListAlerts;

/// <summary>
/// Reads one page of alerts with keyset pagination in triage order: the severity rank descending (the generated column
/// <c>severity_rank</c>), then the raised time ascending, then the id ascending, which the index <c>ix_alerts_triage</c>
/// serves. The cursor holds the last item's rank, raised time and id, so the next page starts right after it without an
/// offset. The filters are not part of the cursor: a client that changes them starts again from the first page.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
/// <param name="options">The alert settings: the SLA behind each item's <c>escalationDueAt</c>.</param>
internal sealed class ListAlertsHandler(MonitoringDbContext db, CursorPaginator paginator, IOptions<AlertOptions> options)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "monitoring.alerts";

    public async Task<PagedResponse<AlertResponse>> HandleAsync(
        AlertListFilter filter,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<AlertCursor>(cursor, pageSize, CursorScope);

        var alerts = db.Alerts.AsQueryable();
        if (filter.Statuses.Count > 0)
        {
            var statuses = filter.Statuses;
            alerts = alerts.Where(alert => statuses.Contains(alert.Status));
        }

        if (filter.Severities.Count > 0)
        {
            var severities = filter.Severities;
            alerts = alerts.Where(alert => severities.Contains(alert.Severity));
        }

        if (filter.Types.Count > 0)
        {
            var types = filter.Types;
            alerts = alerts.Where(alert => types.Contains(alert.Type));
        }

        if (filter.CaseId is { } caseId)
        {
            alerts = alerts.Where(alert => alert.CaseId == caseId);
        }

        if (filter.Escalated is { } escalated)
        {
            alerts = escalated
                ? alerts.Where(alert => alert.EscalatedAt != null)
                : alerts.Where(alert => alert.EscalatedAt == null);
        }

        if (page is { HasCursor: true, After: { } after })
        {
            // timestamptz parameters must be UTC. PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var rank = after.SeverityRank;
            var at = after.RaisedAt.ToUniversalTime();
            var id = after.Id;
            alerts = alerts.Where(alert =>
                EF.Property<int>(alert, AlertConfiguration.SeverityRankProperty) < rank
                || (EF.Property<int>(alert, AlertConfiguration.SeverityRankProperty) == rank
                    && (alert.RaisedAt > at || (alert.RaisedAt == at && alert.Id.CompareTo(id) > 0))));
        }

        // The version (xmin) is a shadow property: read it with the row instead of tracking every alert of the page.
        var rows = await alerts
            .AsNoTracking()
            .OrderByDescending(alert => EF.Property<int>(alert, AlertConfiguration.SeverityRankProperty))
            .ThenBy(alert => alert.RaisedAt)
            .ThenBy(alert => alert.Id)
            .Take(page.FetchSize)
            .Select(alert => new { Alert = alert, Version = EF.Property<uint>(alert, ConcurrencyToken.PropertyName) })
            .ToListAsync(cancellationToken);

        return paginator.ToPage(
            rows.ConvertAll(row => AlertResponse.From(row.Alert, row.Version, options.Value.CriticalAcknowledgementSla)),
            page,
            item => new AlertCursor((int)item.Severity, item.RaisedAt, item.Id));
    }
}

/// <summary>The keyset of the triage order: the last item's severity rank, raised time and id.</summary>
/// <param name="SeverityRank">The item's severity, from 0 (low) to 3 (critical).</param>
/// <param name="RaisedAt">When the item was raised.</param>
/// <param name="Id">The item's id.</param>
internal sealed record AlertCursor(int SeverityRank, DateTimeOffset RaisedAt, Guid Id);
