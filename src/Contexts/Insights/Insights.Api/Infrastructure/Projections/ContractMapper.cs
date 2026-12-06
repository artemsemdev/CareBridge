using CareBridge.BuildingBlocks.Messaging;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Events;
using Cm = CareManagement.Contracts;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;
using No = Notifications.Contracts;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// Maps a consumed integration event to the Domain's <see cref="CareEvent"/>: enums by member name, instants in UTC at
/// PostgreSQL's precision (whole microseconds), so a value merged in memory equals the value read back from a row.
/// </summary>
/// <remarks>
/// An event that breaks its contract (an empty id, an enum member this build does not know, a code longer than its
/// column) can never be projected: it is refused with a <see cref="NonTransientMessageException"/>, which dead-letters
/// it at once instead of retrying it.
/// </remarks>
internal static class ContractMapper
{
    /// <summary>The longest task type, milestone or care-plan template code: the length of the columns that store them.</summary>
    public const int MaxCodeLength = 64;

    /// <summary>The longest rule code, and of the codes that only appear in a timeline summary.</summary>
    public const int MaxRuleCodeLength = 128;

    /// <summary>Maps one event.</summary>
    /// <param name="integrationEvent">The contract instance.</param>
    /// <returns>The Domain's event.</returns>
    /// <exception cref="NonTransientMessageException">The event breaks its contract.</exception>
    public static CareEvent ToDomain(object integrationEvent) => integrationEvent switch
    {
        Cm.CaseOpened e => new CaseOpened(Id(e.CaseId, "caseId"), e.DischargedOn, At(e.OpenedAt)),
        Cm.CaseStatusChanged e => new CaseStatusChanged(
            Id(e.CaseId, "caseId"), Member<CaseStatus>(e.Status), Member<CaseStatus>(e.PreviousStatus), At(e.ChangedAt)),
        Cm.CarePlanActivated e => new CarePlanActivated(
            Id(e.CarePlanId, "carePlanId"),
            Id(e.CaseId, "caseId"),
            Code(e.TemplateCode, MaxRuleCodeLength, "templateCode"),
            e.TemplateVersion,
            [.. (e.Milestones ?? []).Select(m => new PlannedMilestone(Id(m.MilestoneId, "milestoneId"), Code(m.MilestoneCode, MaxCodeLength, "milestoneCode"), m.DueOn))],
            At(e.ActivatedAt)),
        Cm.MilestoneCompleted e => new MilestoneCompleted(
            Id(e.MilestoneId, "milestoneId"),
            Id(e.CarePlanId, "carePlanId"),
            Id(e.CaseId, "caseId"),
            Code(e.MilestoneCode, MaxCodeLength, "milestoneCode"),
            Member<CompletionSource>(e.Source),
            At(e.CompletedAt),
            e.TaskId,
            e.AppointmentId),
        Cm.MilestoneSkipped e => new MilestoneSkipped(
            Id(e.MilestoneId, "milestoneId"), Id(e.CarePlanId, "carePlanId"), Id(e.CaseId, "caseId"), Code(e.MilestoneCode, MaxCodeLength, "milestoneCode"), At(e.SkippedAt)),
        Cm.MilestoneMissed e => new MilestoneMissed(
            Id(e.MilestoneId, "milestoneId"),
            Id(e.CarePlanId, "carePlanId"),
            Id(e.CaseId, "caseId"),
            Code(e.MilestoneCode, MaxCodeLength, "milestoneCode"),
            e.DueOn,
            At(e.MissedAt)),
        Mo.ObservationRecorded e => new ObservationRecorded(
            Id(e.ObservationId, "observationId"), Id(e.CaseId, "caseId"), Code(e.ObservationCode, MaxRuleCodeLength, "observationCode"), At(e.EffectiveAt), At(e.RecordedAt)),
        Mo.AlertRaised e => new AlertRaised(
            Id(e.AlertId, "alertId"),
            Id(e.CaseId, "caseId"),
            Member<AlertType>(e.AlertType),
            Member<AlertSeverity>(e.Severity),
            At(e.RaisedAt),
            RuleCode(e.RuleCode),
            e.ObservationId,
            e.MilestoneId,
            At(e.EffectiveAt)),
        Mo.AlertAcknowledged e => new AlertAcknowledged(
            Id(e.AlertId, "alertId"),
            Id(e.CaseId, "caseId"),
            Member<AlertType>(e.AlertType),
            Member<AlertSeverity>(e.Severity),
            At(e.RaisedAt),
            At(e.AcknowledgedAt),
            RuleCode(e.RuleCode),
            e.MilestoneId,
            At(e.EscalatedAt)),
        Mo.AlertResolved e => new AlertResolved(
            Id(e.AlertId, "alertId"),
            Id(e.CaseId, "caseId"),
            Member<AlertType>(e.AlertType),
            Member<AlertSeverity>(e.Severity),
            At(e.RaisedAt),
            At(e.ResolvedAt),
            RuleCode(e.RuleCode),
            e.MilestoneId,
            At(e.AcknowledgedAt),
            At(e.EscalatedAt)),
        Mo.AlertEscalated e => new AlertEscalated(
            Id(e.AlertId, "alertId"),
            Id(e.CaseId, "caseId"),
            Member<AlertType>(e.AlertType),
            Member<AlertSeverity>(e.Severity),
            At(e.RaisedAt),
            At(e.EscalatedAt),
            RuleCode(e.RuleCode),
            e.MilestoneId),
        Co.TaskCreated e => new TaskCreated(
            Id(e.TaskId, "taskId"),
            Id(e.CaseId, "caseId"),
            Code(e.TaskTypeCode, MaxCodeLength, "taskTypeCode"),
            Member<TaskPriority>(e.Priority),
            At(e.DueAt),
            At(e.CreatedAt),
            e.AlertId,
            e.MilestoneId),
        Co.TaskAssigned e => new TaskAssigned(
            Id(e.TaskId, "taskId"),
            Id(e.CaseId, "caseId"),
            Id(e.AssigneeUserId, "assigneeUserId"),
            Member<TaskPriority>(e.Priority),
            At(e.DueAt),
            At(e.AssignedAt),
            e.PreviousAssigneeUserId),
        Co.TaskStatusChanged e => new TaskStatusChanged(
            Id(e.TaskId, "taskId"), Id(e.CaseId, "caseId"), Member<CareTaskStatus>(e.Status), Member<CareTaskStatus>(e.PreviousStatus), At(e.ChangedAt)),
        Co.TaskCompleted e => new TaskCompleted(
            Id(e.TaskId, "taskId"), Id(e.CaseId, "caseId"), e.CompletedByUserId, At(e.CompletedAt), e.AlertId, e.MilestoneId),
        Co.AppointmentBooked e => new AppointmentBooked(
            Id(e.AppointmentId, "appointmentId"),
            Id(e.CaseId, "caseId"),
            Member<AppointmentType>(e.AppointmentType),
            At(e.ScheduledAt),
            e.DurationMinutes,
            At(e.BookedAt),
            e.MilestoneId),
        Co.AppointmentStatusChanged e => new AppointmentStatusChanged(
            Id(e.AppointmentId, "appointmentId"),
            Id(e.CaseId, "caseId"),
            Member<AppointmentStatus>(e.Status),
            Member<AppointmentStatus>(e.PreviousStatus),
            At(e.ChangedAt)),
        Co.AppointmentCompleted e => new AppointmentCompleted(
            Id(e.AppointmentId, "appointmentId"), Id(e.CaseId, "caseId"), Member<AppointmentType>(e.AppointmentType), At(e.CompletedAt), e.MilestoneId),
        Co.AppointmentMissed e => new AppointmentMissed(
            Id(e.AppointmentId, "appointmentId"),
            Id(e.CaseId, "caseId"),
            Member<AppointmentType>(e.AppointmentType),
            At(e.ScheduledAt),
            At(e.MissedAt),
            Code(e.ReasonCode, MaxRuleCodeLength, "reasonCode"),
            e.MilestoneId),
        No.NotificationSent e => new NotificationSent(
            Id(e.NotificationId, "notificationId"),
            Member<NotificationChannel>(e.Channel),
            Code(e.TemplateCode, MaxRuleCodeLength, "templateCode"),
            At(e.SentAt),
            e.CaseId,
            e.AlertId),
        null => throw new ArgumentNullException(nameof(integrationEvent)),
        _ => throw new NonTransientMessageException($"The event type {integrationEvent.GetType().Name} is not consumed by insights."),
    };

    /// <summary>Converts an instant to UTC at PostgreSQL's precision.</summary>
    /// <param name="instant">The instant.</param>
    /// <returns>The instant in UTC, truncated to whole microseconds.</returns>
    public static DateTimeOffset At(DateTimeOffset instant) => DatabasePrecisionTimeProvider.Truncate(instant.ToUniversalTime());

    private static DateTimeOffset? At(DateTimeOffset? instant) => instant is { } value ? At(value) : null;

    private static Guid Id(Guid id, string field) =>
        id == Guid.Empty ? throw new NonTransientMessageException($"The event's {field} is empty.") : id;

    private static string Code(string? code, int maxLength, string field) =>
        string.IsNullOrWhiteSpace(code) ? throw new NonTransientMessageException($"The event's {field} is empty.")
        : code.Length > maxLength ? throw new NonTransientMessageException($"The event's {field} is longer than {maxLength} characters.")
        : code;

    private static string? RuleCode(string? code) => code is null ? null : Code(code, MaxRuleCodeLength, "ruleCode");

    private static TTarget Member<TTarget>(Enum value)
        where TTarget : struct, Enum =>
        Enum.TryParse<TTarget>(value.ToString(), ignoreCase: false, out var member) && Enum.IsDefined(member)
            ? member
            : throw new NonTransientMessageException($"The {value.GetType().Name} {value} is not known to insights.");
}
