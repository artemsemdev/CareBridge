using Insights.Domain.Events;
using Insights.Domain.Projections;

namespace Insights.Domain.Queries;

/// <summary>The unresolved alerts, by severity.</summary>
/// <param name="Total">All of them.</param>
/// <param name="Critical">Critical ones.</param>
/// <param name="High">High ones.</param>
/// <param name="Medium">Medium ones.</param>
/// <param name="Low">Low ones.</param>
/// <param name="Escalated">How many of them were escalated.</param>
public sealed record OpenAlertCounts(int Total, int Critical, int High, int Medium, int Low, int Escalated);

/// <summary>The tasks that still need work.</summary>
/// <param name="Open">Open, in progress or deferred.</param>
/// <param name="Overdue">Of those, past their due date.</param>
/// <param name="Unassigned">Of those, assigned to nobody.</param>
public sealed record TaskCounts(int Open, int Overdue, int Unassigned);

/// <summary>The readmission risk proxy (<see cref="ReadmissionRiskProxy"/>).</summary>
/// <param name="WindowDays">The window, in days after discharge.</param>
/// <param name="CasesInWindow">Active cases discharged within the window.</param>
/// <param name="AtRiskCases">Of those, the cases with a warning sign.</param>
/// <param name="ReadmittedCases">Cases readmitted within the window of their discharge, in the last window.</param>
public sealed record ReadmissionRisk(int WindowDays, int CasesInWindow, int AtRiskCases, int ReadmittedCases);

/// <summary>The KPIs of the operations dashboard (#87), as of one instant.</summary>
/// <param name="AsOf">The instant every time-dependent value was judged at.</param>
/// <param name="ActiveCases">Cases in follow-up: open, active or on hold.</param>
/// <param name="OpenAlerts">The unresolved alerts.</param>
/// <param name="Tasks">The tasks that need work.</param>
/// <param name="MissedMilestones">Milestones that are currently missed.</param>
/// <param name="UpcomingAppointments">Booked appointments in the next <see cref="InsightsReadModels.UpcomingDays"/> days.</param>
/// <param name="ReadmissionRisk">The readmission risk proxy.</param>
public sealed record DashboardSummary(
    DateTimeOffset AsOf,
    int ActiveCases,
    OpenAlertCounts OpenAlerts,
    TaskCounts Tasks,
    int MissedMilestones,
    int UpcomingAppointments,
    ReadmissionRisk ReadmissionRisk);

/// <summary>One coordinator's open work (or the unassigned work, with no assignee).</summary>
/// <param name="AssigneeUserId">The assignee's user id; <see langword="null"/> for the unassigned tasks.</param>
/// <param name="OpenTasks">Tasks that need work.</param>
/// <param name="OverdueTasks">Of those, past their due date.</param>
public sealed record CoordinatorWorkload(Guid? AssigneeUserId, int OpenTasks, int OverdueTasks);

/// <summary>The tasks completed on one UTC day, by whether they met their SLA.</summary>
/// <param name="Day">The day.</param>
/// <param name="CompletedOnTime">Completed by their due date.</param>
/// <param name="CompletedLate">Completed after it.</param>
public sealed record TaskSlaDay(DateOnly Day, int CompletedOnTime, int CompletedLate);

/// <summary>
/// The read models computed from the projections at query time, in memory. The API answers the same questions with SQL
/// over the projection tables (Insights.Api, Features); the API tests compare both on the same events, so this is the
/// executable definition of every number the dashboard shows.
/// </summary>
public static class InsightsReadModels
{
    /// <summary>How far ahead an appointment counts as upcoming.</summary>
    public const int UpcomingDays = 7;

    /// <summary>Computes the dashboard.</summary>
    /// <param name="state">The projections.</param>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns>The KPIs.</returns>
    public static DashboardSummary Dashboard(ProjectionState state, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(state);

        var openAlerts = state.Alerts.Values.Where(alert => alert.IsOpen).ToList();
        var openTasks = state.Tasks.Values.Where(task => task.IsOpen).ToList();
        var missed = state.Milestones.Values.Where(milestone => milestone.Status == MilestoneStatus.Missed).ToList();

        var inWindow = state.Cases.Values.Where(@case => ReadmissionRiskProxy.IsInWindow(@case, asOf)).Select(@case => @case.CaseId).ToHashSet();
        var warned = openAlerts.Where(alert => AlertState.UrgentSeverities.Contains(alert.Severity)).Select(alert => alert.CaseId)
            .Concat(missed.Select(milestone => milestone.CaseId))
            .Concat(state.Appointments.Values.Where(appointment => ReadmissionRiskProxy.IsRecentMiss(appointment, asOf)).Select(appointment => appointment.CaseId))
            .ToHashSet();

        return new DashboardSummary(
            asOf,
            state.Cases.Values.Count(@case => @case.IsActive),
            new OpenAlertCounts(
                openAlerts.Count,
                openAlerts.Count(alert => alert.Severity == AlertSeverity.Critical),
                openAlerts.Count(alert => alert.Severity == AlertSeverity.High),
                openAlerts.Count(alert => alert.Severity == AlertSeverity.Medium),
                openAlerts.Count(alert => alert.Severity == AlertSeverity.Low),
                openAlerts.Count(alert => alert.EscalatedAt is not null)),
            new TaskCounts(openTasks.Count, openTasks.Count(task => task.IsOverdueAt(asOf)), openTasks.Count(task => task.AssigneeUserId is null)),
            missed.Count,
            state.Appointments.Values.Count(appointment =>
                appointment.Status == AppointmentStatus.Booked && appointment.ScheduledAt >= asOf && appointment.ScheduledAt < asOf.AddDays(UpcomingDays)),
            new ReadmissionRisk(
                ReadmissionRiskProxy.WindowDays,
                inWindow.Count,
                inWindow.Count(warned.Contains),
                state.Cases.Values.Count(@case => ReadmissionRiskProxy.IsRecentReadmission(@case, asOf))));
    }

    /// <summary>Computes the open work per coordinator: the most loaded first, the unassigned work last.</summary>
    /// <param name="state">The projections.</param>
    /// <param name="asOf">The instant to judge at.</param>
    /// <returns>One row per assignee with open work.</returns>
    public static IReadOnlyList<CoordinatorWorkload> Workload(ProjectionState state, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(state);

        return
        [
            .. state.Tasks.Values
                .Where(task => task.IsOpen)
                .GroupBy(task => task.AssigneeUserId)
                .Select(group => new CoordinatorWorkload(group.Key, group.Count(), group.Count(task => task.IsOverdueAt(asOf))))
                .OrderBy(row => row.AssigneeUserId is null)
                .ThenByDescending(row => row.OpenTasks)
                .ThenBy(row => row.AssigneeUserId),
        ];
    }

    /// <summary>Computes the SLA compliance of the tasks completed on each day of a range, every day included.</summary>
    /// <param name="state">The projections.</param>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <returns>One row per day, oldest first.</returns>
    public static IReadOnlyList<TaskSlaDay> TaskSla(ProjectionState state, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(state);

        var completed = state.Tasks.Values
            .Where(task => task.CompletedOnTime is not null)
            .GroupBy(task => AlertDayStats.DayOf(task.CompletedAt!.Value))
            .ToDictionary(group => group.Key, group => (OnTime: group.Count(task => task.CompletedOnTime == true), Late: group.Count(task => task.CompletedOnTime == false)));
        return [.. Days(from, to).Select(day => completed.TryGetValue(day, out var counts) ? new TaskSlaDay(day, counts.OnTime, counts.Late) : new TaskSlaDay(day, 0, 0))];
    }

    /// <summary>Returns the daily alert counts of a range, every day and severity included.</summary>
    /// <param name="state">The projections.</param>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <returns>One row per day and severity, oldest first, severities in order.</returns>
    public static IReadOnlyList<AlertDayStats> AlertStats(ProjectionState state, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(state);

        return
        [
            .. Days(from, to).SelectMany(day => Enum.GetValues<AlertSeverity>().Select(severity =>
                state.AlertDays.TryGetValue((day, severity), out var stats) ? stats : new AlertDayStats(day, severity, 0, 0, 0, 0))),
        ];
    }

    /// <summary>Returns every day of a range, oldest first.</summary>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day, not before <paramref name="from"/>.</param>
    /// <returns>The days.</returns>
    public static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            yield return day;
        }
    }
}
