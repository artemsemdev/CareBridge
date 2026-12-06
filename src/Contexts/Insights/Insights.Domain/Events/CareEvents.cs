namespace Insights.Domain.Events;

// The facts insights projects: one record per integration event it consumes, with the fields it uses. They mirror the
// published contracts (docs/architecture/event-contract-policy.md §7) and are just as PHI-free: identifiers, codes,
// statuses and instants. Notification-sent drops the recipient: no projection needs it.

/// <summary><c>carebridge.care-management.case-opened</c>.</summary>
public sealed record CaseOpened(Guid CaseId, DateOnly DischargedOn, DateTimeOffset OpenedAt);

/// <summary><c>carebridge.care-management.case-status-changed</c>.</summary>
public sealed record CaseStatusChanged(Guid CaseId, CaseStatus Status, CaseStatus PreviousStatus, DateTimeOffset ChangedAt);

/// <summary>A milestone of an activated care plan.</summary>
public sealed record PlannedMilestone(Guid MilestoneId, string MilestoneCode, DateOnly DueOn);

/// <summary><c>carebridge.care-management.care-plan-activated</c>.</summary>
public sealed record CarePlanActivated(
    Guid CarePlanId,
    Guid CaseId,
    string TemplateCode,
    int TemplateVersion,
    IReadOnlyList<PlannedMilestone> Milestones,
    DateTimeOffset ActivatedAt);

/// <summary><c>carebridge.care-management.milestone-completed</c>.</summary>
public sealed record MilestoneCompleted(
    Guid MilestoneId,
    Guid CarePlanId,
    Guid CaseId,
    string MilestoneCode,
    CompletionSource Source,
    DateTimeOffset CompletedAt,
    Guid? TaskId = null,
    Guid? AppointmentId = null);

/// <summary><c>carebridge.care-management.milestone-skipped</c>.</summary>
public sealed record MilestoneSkipped(Guid MilestoneId, Guid CarePlanId, Guid CaseId, string MilestoneCode, DateTimeOffset SkippedAt);

/// <summary><c>carebridge.care-management.milestone-missed</c>.</summary>
public sealed record MilestoneMissed(Guid MilestoneId, Guid CarePlanId, Guid CaseId, string MilestoneCode, DateOnly DueOn, DateTimeOffset MissedAt);

/// <summary><c>carebridge.monitoring.observation-recorded</c>: the fact of a reading, never its value.</summary>
public sealed record ObservationRecorded(Guid ObservationId, Guid CaseId, string ObservationCode, DateTimeOffset EffectiveAt, DateTimeOffset RecordedAt);

/// <summary>
/// <c>carebridge.monitoring.alert-raised</c>. <see cref="RaisedAt"/> is monitoring's processing time;
/// <see cref="EffectiveAt"/>, when the reading that raised a rule alert was taken.
/// </summary>
public sealed record AlertRaised(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    string? RuleCode = null,
    Guid? ObservationId = null,
    Guid? MilestoneId = null,
    DateTimeOffset? EffectiveAt = null);

/// <summary><c>carebridge.monitoring.alert-acknowledged</c>.</summary>
public sealed record AlertAcknowledged(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    DateTimeOffset AcknowledgedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null,
    DateTimeOffset? EscalatedAt = null);

/// <summary><c>carebridge.monitoring.alert-resolved</c>.</summary>
public sealed record AlertResolved(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    DateTimeOffset ResolvedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null,
    DateTimeOffset? AcknowledgedAt = null,
    DateTimeOffset? EscalatedAt = null);

/// <summary><c>carebridge.monitoring.alert-escalated</c>.</summary>
public sealed record AlertEscalated(
    Guid AlertId,
    Guid CaseId,
    AlertType AlertType,
    AlertSeverity Severity,
    DateTimeOffset RaisedAt,
    DateTimeOffset EscalatedAt,
    string? RuleCode = null,
    Guid? MilestoneId = null);

/// <summary><c>carebridge.coordination.task-created</c>.</summary>
public sealed record TaskCreated(
    Guid TaskId,
    Guid CaseId,
    string TaskTypeCode,
    TaskPriority Priority,
    DateTimeOffset DueAt,
    DateTimeOffset CreatedAt,
    Guid? AlertId = null,
    Guid? MilestoneId = null);

/// <summary><c>carebridge.coordination.task-assigned</c>: the assignee is a user id, never a name.</summary>
public sealed record TaskAssigned(
    Guid TaskId,
    Guid CaseId,
    Guid AssigneeUserId,
    TaskPriority Priority,
    DateTimeOffset DueAt,
    DateTimeOffset AssignedAt,
    Guid? PreviousAssigneeUserId = null);

/// <summary><c>carebridge.coordination.task-status-changed</c>.</summary>
public sealed record TaskStatusChanged(Guid TaskId, Guid CaseId, CareTaskStatus Status, CareTaskStatus PreviousStatus, DateTimeOffset ChangedAt);

/// <summary><c>carebridge.coordination.task-completed</c>.</summary>
public sealed record TaskCompleted(
    Guid TaskId,
    Guid CaseId,
    Guid CompletedByUserId,
    DateTimeOffset CompletedAt,
    Guid? AlertId = null,
    Guid? MilestoneId = null);

/// <summary><c>carebridge.coordination.appointment-booked</c>.</summary>
public sealed record AppointmentBooked(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset ScheduledAt,
    int DurationMinutes,
    DateTimeOffset BookedAt,
    Guid? MilestoneId = null);

/// <summary><c>carebridge.coordination.appointment-status-changed</c>.</summary>
public sealed record AppointmentStatusChanged(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentStatus Status,
    AppointmentStatus PreviousStatus,
    DateTimeOffset ChangedAt);

/// <summary><c>carebridge.coordination.appointment-completed</c>.</summary>
public sealed record AppointmentCompleted(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset CompletedAt,
    Guid? MilestoneId = null);

/// <summary><c>carebridge.coordination.appointment-missed</c>.</summary>
public sealed record AppointmentMissed(
    Guid AppointmentId,
    Guid CaseId,
    AppointmentType AppointmentType,
    DateTimeOffset ScheduledAt,
    DateTimeOffset MissedAt,
    string ReasonCode,
    Guid? MilestoneId = null);

/// <summary><c>carebridge.notifications.notification-sent</c>, without its recipient.</summary>
public sealed record NotificationSent(
    Guid NotificationId,
    NotificationChannel Channel,
    string TemplateCode,
    DateTimeOffset SentAt,
    Guid? CaseId = null,
    Guid? AlertId = null);
