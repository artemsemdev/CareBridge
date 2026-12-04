using Insights.Domain.Events;

namespace Insights.Domain.Projections;

/// <summary>The kind of thing a timeline entry is about, for the timeline's category filter (#88).</summary>
public enum TimelineCategory
{
    /// <summary>The case itself: opened, status changes.</summary>
    Case,

    /// <summary>The care plan and its milestones.</summary>
    CarePlan,

    /// <summary>A recorded observation (never its value).</summary>
    Observation,

    /// <summary>An alert's lifecycle.</summary>
    Alert,

    /// <summary>A care task's lifecycle.</summary>
    Task,

    /// <summary>An appointment's lifecycle.</summary>
    Appointment,

    /// <summary>A notification sent about the case.</summary>
    Notification,
}

/// <summary>
/// One entry of a case's timeline (table <c>case_timeline</c>): one per archived event of the case, keyed by the event's
/// id, so a redelivered event never adds a second entry. The summary is built from codes, statuses and instants only, never
/// from a reading, a name or free text.
/// </summary>
/// <param name="EventId">The event the entry records.</param>
/// <param name="CaseId">The case.</param>
/// <param name="Category">What the entry is about.</param>
/// <param name="EventType">The event's short name, for example <c>alert-raised</c>.</param>
/// <param name="OccurredAt">When it happened, by the producer's clock.</param>
/// <param name="Summary">One PHI-free line, for example <c>High threshold alert raised (rule bp-systolic-high)</c>.</param>
/// <param name="Severity">The alert's severity, for alert entries.</param>
/// <param name="CarePlanId">The related care plan, if any.</param>
/// <param name="MilestoneId">The related milestone, if any.</param>
/// <param name="ObservationId">The related observation, if any.</param>
/// <param name="AlertId">The related alert, if any.</param>
/// <param name="TaskId">The related task, if any.</param>
/// <param name="AppointmentId">The related appointment, if any.</param>
/// <param name="NotificationId">The related notification, if any.</param>
public sealed record TimelineEntry(
    Guid EventId,
    Guid CaseId,
    TimelineCategory Category,
    string EventType,
    DateTimeOffset OccurredAt,
    string Summary,
    AlertSeverity? Severity = null,
    Guid? CarePlanId = null,
    Guid? MilestoneId = null,
    Guid? ObservationId = null,
    Guid? AlertId = null,
    Guid? TaskId = null,
    Guid? AppointmentId = null,
    Guid? NotificationId = null)
{
    /// <summary>The longest summary the projection writes (the column's length).</summary>
    public const int MaxSummaryLength = 200;

    /// <summary>The longest event type (the column's length).</summary>
    public const int MaxEventTypeLength = 64;
}
