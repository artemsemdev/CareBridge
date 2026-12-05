namespace Notifications.Domain.Routing;

/// <summary>How urgent an alert is: monitoring's severity, from the least to the most urgent.</summary>
public enum Severity
{
    /// <summary>Worth a look at the next routine review.</summary>
    Low,

    /// <summary>Review today.</summary>
    Medium,

    /// <summary>Act today.</summary>
    High,

    /// <summary>Act now.</summary>
    Critical,
}

/// <summary>What raised an alert: monitoring's alert type.</summary>
public enum AlertType
{
    /// <summary>A threshold rule graded one reading as abnormal.</summary>
    Threshold,

    /// <summary>A trend rule found a change over a case's readings.</summary>
    Trend,

    /// <summary>A care-plan milestone was missed.</summary>
    MissedMilestone,
}

/// <summary>
/// The fact a notification is about, as the integration event carries it: an alert (<see cref="AlertTrigger"/>) or a
/// missed appointment (<see cref="AppointmentMissedTrigger"/>). It holds identifiers, codes and instants only, so nothing
/// rendered from it can carry a reading, a name or a note.
/// </summary>
/// <param name="Kind">What the notification tells.</param>
/// <param name="SourceId">
/// The thing the event is about: the alert, or the appointment. With <paramref name="Kind"/>, the source of the
/// notifications: a recipient gets at most one notification per channel for a source.
/// </param>
/// <param name="CaseId">The case it is about: the only reference to the patient a notification may carry.</param>
/// <param name="OccurredAt">When it happened.</param>
public abstract record NotificationTrigger(NotificationKind Kind, Guid SourceId, Guid CaseId, DateTimeOffset OccurredAt);

/// <summary>An alert monitoring raised or escalated (<c>alert-raised</c>, <c>alert-escalated</c>).</summary>
/// <param name="Kind">Raised or escalated.</param>
/// <param name="AlertId">The alert.</param>
/// <param name="CaseId">The case it is about: the only reference to the patient a notification may carry.</param>
/// <param name="Severity">How urgent the alert is.</param>
/// <param name="AlertType">What raised it.</param>
/// <param name="RuleCode">The rule id of a threshold or trend alert, for example <c>threshold.heart-rate</c>.</param>
/// <param name="OccurredAt">When the alert was raised, or escalated for <see cref="NotificationKind.AlertEscalated"/>.</param>
public sealed record AlertTrigger(
    NotificationKind Kind,
    Guid AlertId,
    Guid CaseId,
    Severity Severity,
    AlertType AlertType,
    string? RuleCode,
    DateTimeOffset OccurredAt) : NotificationTrigger(Kind, AlertId, CaseId, OccurredAt)
{
    /// <summary>Gets the alert: the trigger's <see cref="NotificationTrigger.SourceId"/>, so a copy made with <c>with</c> keeps them one value.</summary>
    public Guid AlertId { get => SourceId; init => SourceId = value; }
}
