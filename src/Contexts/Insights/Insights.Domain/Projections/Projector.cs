using System.Globalization;
using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>
/// The rows one event contributes to each projection, before they are merged into what is already there. A field is
/// <see langword="null"/> (or the list empty) when the event does not touch that projection.
/// </summary>
/// <param name="Timeline">The case's timeline entry; <see langword="null"/> for a notification about no case.</param>
/// <param name="Case">The case's partial state.</param>
/// <param name="Alert">The alert's partial state.</param>
/// <param name="Task">The task's partial state.</param>
/// <param name="Milestones">The milestones' partial states: several for an activated care plan.</param>
/// <param name="Appointment">The appointment's partial state.</param>
/// <param name="AlertDay">The alert's count on the day of the event.</param>
public sealed record ProjectionChanges(
    TimelineEntry? Timeline,
    CaseState? Case,
    AlertState? Alert,
    TaskState? Task,
    IReadOnlyList<MilestoneState> Milestones,
    AppointmentState? Appointment,
    AlertDayStats? AlertDay);

/// <summary>
/// Turns one archived event into its <see cref="ProjectionChanges"/>: a pure function of the event, the same for the live
/// consumer and for a rebuild. Merging the changes of a set of events (<see cref="ProjectionState"/>, or the rows in
/// PostgreSQL) gives the same projections whatever the order and however often each event is merged, except for the
/// counts of <see cref="AlertDayStats"/>, which the event archive keeps to one per event id.
/// </summary>
public static class Projector
{
    /// <summary>Returns the changes of one event.</summary>
    /// <param name="archived">The event.</param>
    /// <returns>The changes.</returns>
    public static ProjectionChanges Project(ArchivedEvent archived)
    {
        ArgumentNullException.ThrowIfNull(archived);

        var id = archived.EventId;
        var name = archived.Name;
        return archived.Event switch
        {
            CaseOpened e => Changes(
                new TimelineEntry(id, e.CaseId, TimelineCategory.Case, name, e.OpenedAt, $"Case opened, discharged on {Day(e.DischargedOn)}"),
                @case: new CaseState(e.CaseId, e.DischargedOn, e.OpenedAt, CaseStatus.Open, e.OpenedAt, null)),
            CaseStatusChanged e => Changes(
                new TimelineEntry(id, e.CaseId, TimelineCategory.Case, name, e.ChangedAt, $"Case moved from {e.PreviousStatus} to {e.Status}"),
                @case: new CaseState(e.CaseId, null, null, e.Status, e.ChangedAt, e.Status == CaseStatus.Readmitted ? e.ChangedAt : null)),
            CarePlanActivated e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.CarePlan,
                    name,
                    e.ActivatedAt,
                    $"Care plan {e.TemplateCode} v{e.TemplateVersion} activated with {e.Milestones.Count} milestones",
                    CarePlanId: e.CarePlanId),
                milestones:
                [
                    .. e.Milestones.Select(milestone => new MilestoneState(
                        milestone.MilestoneId, e.CaseId, e.CarePlanId, milestone.MilestoneCode, milestone.DueOn, MilestoneStatus.Planned, e.ActivatedAt)),
                ]),
            MilestoneCompleted e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.CarePlan,
                    name,
                    e.CompletedAt,
                    $"Milestone {e.MilestoneCode} completed ({Completion(e.Source)})",
                    CarePlanId: e.CarePlanId,
                    MilestoneId: e.MilestoneId,
                    TaskId: e.TaskId,
                    AppointmentId: e.AppointmentId),
                milestones: [new MilestoneState(e.MilestoneId, e.CaseId, e.CarePlanId, e.MilestoneCode, null, MilestoneStatus.Completed, e.CompletedAt)]),
            MilestoneSkipped e => Changes(
                new TimelineEntry(
                    id, e.CaseId, TimelineCategory.CarePlan, name, e.SkippedAt, $"Milestone {e.MilestoneCode} skipped", CarePlanId: e.CarePlanId, MilestoneId: e.MilestoneId),
                milestones: [new MilestoneState(e.MilestoneId, e.CaseId, e.CarePlanId, e.MilestoneCode, null, MilestoneStatus.Skipped, e.SkippedAt)]),
            MilestoneMissed e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.CarePlan,
                    name,
                    e.MissedAt,
                    $"Milestone {e.MilestoneCode} missed, due on {Day(e.DueOn)}",
                    CarePlanId: e.CarePlanId,
                    MilestoneId: e.MilestoneId),
                milestones: [new MilestoneState(e.MilestoneId, e.CaseId, e.CarePlanId, e.MilestoneCode, e.DueOn, MilestoneStatus.Missed, e.MissedAt)]),
            ObservationRecorded e => Changes(
                new TimelineEntry(
                    id, e.CaseId, TimelineCategory.Observation, name, e.RecordedAt, $"Observation {e.ObservationCode} recorded", ObservationId: e.ObservationId)),
            AlertRaised e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.Alert,
                    name,
                    e.RaisedAt,
                    $"{e.Severity} {AlertKind(e.AlertType)} alert raised{Rule(e.RuleCode)}",
                    e.Severity,
                    MilestoneId: e.MilestoneId,
                    ObservationId: e.ObservationId,
                    AlertId: e.AlertId),
                alert: new AlertState(e.AlertId, e.CaseId, e.AlertType, e.Severity, e.RaisedAt, e.RuleCode, e.MilestoneId, null, null, null),
                alertDay: new AlertDayStats(AlertDayStats.DayOf(e.RaisedAt), e.Severity, 1, 0, 0, 0)),
            AlertAcknowledged e => Changes(
                AlertEntry(id, name, e.CaseId, e.AlertId, e.Severity, e.AcknowledgedAt, "acknowledged", e.MilestoneId),
                alert: new AlertState(e.AlertId, e.CaseId, e.AlertType, e.Severity, e.RaisedAt, e.RuleCode, e.MilestoneId, e.AcknowledgedAt, e.EscalatedAt, null),
                alertDay: new AlertDayStats(AlertDayStats.DayOf(e.AcknowledgedAt), e.Severity, 0, 1, 0, 0)),
            AlertEscalated e => Changes(
                AlertEntry(id, name, e.CaseId, e.AlertId, e.Severity, e.EscalatedAt, "escalated", e.MilestoneId),
                alert: new AlertState(e.AlertId, e.CaseId, e.AlertType, e.Severity, e.RaisedAt, e.RuleCode, e.MilestoneId, null, e.EscalatedAt, null),
                alertDay: new AlertDayStats(AlertDayStats.DayOf(e.EscalatedAt), e.Severity, 0, 0, 1, 0)),
            AlertResolved e => Changes(
                AlertEntry(id, name, e.CaseId, e.AlertId, e.Severity, e.ResolvedAt, "resolved", e.MilestoneId),
                alert: new AlertState(e.AlertId, e.CaseId, e.AlertType, e.Severity, e.RaisedAt, e.RuleCode, e.MilestoneId, e.AcknowledgedAt, e.EscalatedAt, e.ResolvedAt),
                alertDay: new AlertDayStats(AlertDayStats.DayOf(e.ResolvedAt), e.Severity, 0, 0, 0, 1)),
            TaskCreated e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.Task,
                    name,
                    e.CreatedAt,
                    $"Task {e.TaskTypeCode} created, {e.Priority} priority, due {Instant(e.DueAt)}",
                    MilestoneId: e.MilestoneId,
                    AlertId: e.AlertId,
                    TaskId: e.TaskId),
                task: new TaskState(
                    e.TaskId, e.CaseId, e.TaskTypeCode, e.CreatedAt, e.AlertId, e.MilestoneId, e.Priority, e.DueAt, e.CreatedAt, null, null, CareTaskStatus.Open, e.CreatedAt, null)),
            TaskAssigned e => Changes(
                new TimelineEntry(
                    id, e.CaseId, TimelineCategory.Task, name, e.AssignedAt, e.PreviousAssigneeUserId is null ? "Task assigned" : "Task reassigned", TaskId: e.TaskId),
                task: new TaskState(
                    e.TaskId, e.CaseId, null, null, null, null, e.Priority, e.DueAt, e.AssignedAt, e.AssigneeUserId, e.AssignedAt, null, null, null)),
            TaskStatusChanged e => Changes(
                new TimelineEntry(id, e.CaseId, TimelineCategory.Task, name, e.ChangedAt, $"Task moved from {e.PreviousStatus} to {e.Status}", TaskId: e.TaskId),
                task: new TaskState(
                    e.TaskId,
                    e.CaseId,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    e.Status,
                    e.ChangedAt,
                    e.Status == CareTaskStatus.Completed ? e.ChangedAt : null)),
            TaskCompleted e => Changes(
                new TimelineEntry(
                    id, e.CaseId, TimelineCategory.Task, name, e.CompletedAt, "Task completed", MilestoneId: e.MilestoneId, AlertId: e.AlertId, TaskId: e.TaskId),
                task: new TaskState(
                    e.TaskId, e.CaseId, null, null, e.AlertId, e.MilestoneId, null, null, null, null, null, CareTaskStatus.Completed, e.CompletedAt, e.CompletedAt)),
            AppointmentBooked e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.Appointment,
                    name,
                    e.BookedAt,
                    $"{e.AppointmentType} appointment booked for {Instant(e.ScheduledAt)}",
                    MilestoneId: e.MilestoneId,
                    AppointmentId: e.AppointmentId),
                appointment: new AppointmentState(e.AppointmentId, e.CaseId, e.AppointmentType, e.ScheduledAt, AppointmentStatus.Booked, e.BookedAt, null)),
            AppointmentStatusChanged e => Changes(
                new TimelineEntry(
                    id, e.CaseId, TimelineCategory.Appointment, name, e.ChangedAt, $"Appointment moved from {e.PreviousStatus} to {e.Status}", AppointmentId: e.AppointmentId),
                appointment: new AppointmentState(e.AppointmentId, e.CaseId, null, null, e.Status, e.ChangedAt, null)),
            AppointmentCompleted e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.Appointment,
                    name,
                    e.CompletedAt,
                    $"{e.AppointmentType} appointment completed",
                    MilestoneId: e.MilestoneId,
                    AppointmentId: e.AppointmentId),
                appointment: new AppointmentState(e.AppointmentId, e.CaseId, e.AppointmentType, null, AppointmentStatus.Completed, e.CompletedAt, null)),
            AppointmentMissed e => Changes(
                new TimelineEntry(
                    id,
                    e.CaseId,
                    TimelineCategory.Appointment,
                    name,
                    e.MissedAt,
                    $"{e.AppointmentType} appointment missed ({e.ReasonCode})",
                    MilestoneId: e.MilestoneId,
                    AppointmentId: e.AppointmentId),
                appointment: new AppointmentState(e.AppointmentId, e.CaseId, e.AppointmentType, e.ScheduledAt, null, null, e.MissedAt)),
            NotificationSent e => Changes(
                e.CaseId is { } caseId
                    ? new TimelineEntry(
                        id,
                        caseId,
                        TimelineCategory.Notification,
                        name,
                        e.SentAt,
                        $"{(e.Channel == NotificationChannel.Email ? "E-mail" : "In-app")} notification sent ({e.TemplateCode})",
                        AlertId: e.AlertId,
                        NotificationId: e.NotificationId)
                    : null),
        };
    }

    /// <summary>Returns the timeline category of an event, also for one that has no timeline entry.</summary>
    /// <param name="careEvent">The event.</param>
    /// <returns>The category.</returns>
    public static TimelineCategory CategoryOf(CareEvent careEvent) => careEvent switch
    {
        CaseOpened or CaseStatusChanged => TimelineCategory.Case,
        CarePlanActivated or MilestoneCompleted or MilestoneSkipped or MilestoneMissed => TimelineCategory.CarePlan,
        ObservationRecorded => TimelineCategory.Observation,
        AlertRaised or AlertAcknowledged or AlertResolved or AlertEscalated => TimelineCategory.Alert,
        TaskCreated or TaskAssigned or TaskStatusChanged or TaskCompleted => TimelineCategory.Task,
        AppointmentBooked or AppointmentStatusChanged or AppointmentCompleted or AppointmentMissed => TimelineCategory.Appointment,
        NotificationSent => TimelineCategory.Notification,
    };

    private static ProjectionChanges Changes(
        TimelineEntry? timeline,
        CaseState? @case = null,
        AlertState? alert = null,
        TaskState? task = null,
        IReadOnlyList<MilestoneState>? milestones = null,
        AppointmentState? appointment = null,
        AlertDayStats? alertDay = null) =>
        new(timeline is null ? null : Bounded(timeline), @case, alert, task, milestones ?? [], appointment, alertDay);

    private static TimelineEntry AlertEntry(
        Guid id, string name, Guid caseId, Guid alertId, AlertSeverity severity, DateTimeOffset at, string what, Guid? milestoneId) =>
        new(id, caseId, TimelineCategory.Alert, name, at, $"{severity} alert {what}", severity, MilestoneId: milestoneId, AlertId: alertId);

    // A code from another context is short, but the column is bounded: never let one oversized code refuse the event.
    private static TimelineEntry Bounded(TimelineEntry entry) =>
        entry.Summary.Length <= TimelineEntry.MaxSummaryLength
            ? entry
            : entry with { Summary = string.Concat(entry.Summary.AsSpan(0, TimelineEntry.MaxSummaryLength - 1), "…") };

    private static string AlertKind(AlertType type) => type switch
    {
        AlertType.Threshold => "threshold",
        AlertType.Trend => "trend",
        AlertType.MissedMilestone => "missed-milestone",
        _ => type.ToString(),
    };

    private static string Completion(CompletionSource source) => source switch
    {
        CompletionSource.Task => "by a task",
        CompletionSource.Appointment => "by an appointment",
        _ => "manually",
    };

    private static string Rule(string? ruleCode) => ruleCode is null ? string.Empty : $" (rule {ruleCode})";

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Instant(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
