using CareBridge.BuildingBlocks.Api.Endpoints;
using Insights.Api.Features.Shared;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Events;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Features.GetDashboard;

/// <summary>
/// Maps <c>GET /api/v1/insights/dashboard</c>: the KPI cards of the operations dashboard (#87), computed from the
/// projections at the time of the request.
/// </summary>
internal sealed class GetDashboardEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/dashboard", Handle)
            .WithName("GetInsightsDashboard")
            .WithSummary("Get the dashboard")
            .WithDescription(
                "Returns the dashboard's key figures as of now (asOf): active cases (open, active or on hold), open alerts by "
                + "severity, open, overdue and unassigned tasks, missed milestones, booked appointments in the next 7 days, and "
                + "the 30-day readmission risk proxy. Overdue is decided at request time: an open task whose due time has "
                + "passed. The risk proxy counts the active cases discharged in the last 30 days, those of them with an open "
                + "high or critical alert, a missed milestone or an appointment missed in the last 30 days (at risk), and the "
                + "cases readmitted in the last 30 days within 30 days of their discharge. Insights is eventually consistent: "
                + "an event is counted once insights has consumed it.")
            .AddOpenApiOperationTransformer(InsightsApiExamples.GetDashboard);

    private static async Task<Ok<DashboardSummary>> Handle(GetDashboardHandler handler, CancellationToken cancellationToken) =>
        TypedResults.Ok(await handler.HandleAsync(cancellationToken));
}

/// <summary>
/// Computes the <see cref="DashboardSummary"/> in PostgreSQL: each figure is one query on a partial index (open alerts,
/// open tasks, missed milestones), and only the case ids the readmission risk proxy combines are read back. The
/// definitions are those of <see cref="InsightsReadModels.Dashboard"/>, which the tests compare it with.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="clock">The clock: the summary's <c>asOf</c>.</param>
internal sealed class GetDashboardHandler(InsightsDbContext db, TimeProvider clock)
{
    public async Task<DashboardSummary> HandleAsync(CancellationToken cancellationToken)
    {
        var asOf = clock.GetUtcNow();
        var active = CaseState.ActiveStatuses.Cast<CaseStatus?>().ToList();
        var openStatuses = TaskState.OpenStatuses.Cast<CareTaskStatus?>().ToList();
        var urgent = AlertState.UrgentSeverities.ToList();
        var windowStart = ReadmissionRiskProxy.WindowStart(asOf);
        var windowFrom = asOf.AddDays(-ReadmissionRiskProxy.WindowDays);
        var upcomingTo = asOf.AddDays(InsightsReadModels.UpcomingDays);

        var cases = db.Cases.AsNoTracking();
        var activeCases = await cases.CountAsync(state => active.Contains(state.Status), cancellationToken);

        var alerts = await db.Alerts.AsNoTracking()
            .Where(alert => alert.ResolvedAt == null)
            .GroupBy(alert => alert.Severity)
            .Select(group => new { Severity = group.Key, Open = group.Count(), Escalated = group.Count(alert => alert.EscalatedAt != null) })
            .ToListAsync(cancellationToken);
        int Open(AlertSeverity severity) => alerts.Where(row => row.Severity == severity).Sum(row => row.Open);

        var openTasks = db.Tasks.AsNoTracking().Where(task => openStatuses.Contains(task.Status));
        var tasks = new TaskCounts(
            await openTasks.CountAsync(cancellationToken),
            await openTasks.CountAsync(task => task.DueAt < asOf, cancellationToken),
            await openTasks.CountAsync(task => task.AssigneeUserId == null, cancellationToken));

        var missed = db.Milestones.AsNoTracking().Where(milestone => milestone.Status == MilestoneStatus.Missed);
        var missedMilestones = await missed.CountAsync(cancellationToken);

        var upcoming = await db.Appointments.AsNoTracking().CountAsync(
            appointment => appointment.Status == AppointmentStatus.Booked && appointment.ScheduledAt >= asOf && appointment.ScheduledAt < upcomingTo,
            cancellationToken);

        // The risk proxy: the active cases discharged in the window, and those of them with a warning sign.
        var inWindow = cases.Where(state => active.Contains(state.Status) && state.DischargedOn >= windowStart);
        var casesInWindow = await inWindow.CountAsync(cancellationToken);
        var atRisk = await inWindow.CountAsync(
            state => db.Alerts.Any(alert => alert.CaseId == state.CaseId && alert.ResolvedAt == null && urgent.Contains(alert.Severity))
                || db.Milestones.Any(milestone => milestone.CaseId == state.CaseId && milestone.Status == MilestoneStatus.Missed)
                || db.Appointments.Any(appointment => appointment.CaseId == state.CaseId && appointment.MissedAt != null
                    && appointment.MissedAt <= asOf && appointment.MissedAt > windowFrom),
            cancellationToken);

        // Readmissions in the window, filtered by the proxy's own rule (readmitted within 30 days of the discharge).
        var readmitted = (await cases
                .Where(state => state.ReadmittedAt != null && state.ReadmittedAt <= asOf && state.ReadmittedAt > windowFrom)
                .ToListAsync(cancellationToken))
            .Count(state => ReadmissionRiskProxy.IsRecentReadmission(state, asOf));

        return new DashboardSummary(
            asOf,
            activeCases,
            new OpenAlertCounts(
                alerts.Sum(row => row.Open),
                Open(AlertSeverity.Critical),
                Open(AlertSeverity.High),
                Open(AlertSeverity.Medium),
                Open(AlertSeverity.Low),
                alerts.Sum(row => row.Escalated)),
            tasks,
            missedMilestones,
            upcoming,
            new ReadmissionRisk(ReadmissionRiskProxy.WindowDays, casesInWindow, atRisk, readmitted));
    }
}
