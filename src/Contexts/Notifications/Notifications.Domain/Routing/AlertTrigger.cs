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
/// The fact a notification is about: an alert monitoring raised or escalated, as the integration event carries it. It
/// holds identifiers, codes and instants only, so nothing rendered from it can carry a reading, a name or a note.
/// </summary>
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
    DateTimeOffset OccurredAt);
