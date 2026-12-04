using System.Globalization;

namespace Coordination.Domain.CareTasks;

/// <summary>
/// How a monitoring alert becomes a task: whether it gets one, its type, priority, title and description. The rules of the
/// v0.6 <c>AlertRaisedHandler</c>, ported as the <c>task/alert-to-task-mapping</c> acceptance cases.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which alerts.</b> v0.6 created a task for every alert, and so does v2 by default: the minimum severity
/// (<c>Coordination:Tasks:MinimumAlertSeverity</c>) is Low. The PRD (FR-4) lets policy decide whether an alert triggers a
/// task, so a deployment can raise it, for example to Medium, and keep low alerts in monitoring's triage queue only.
/// </para>
/// <para>
/// <b>Titles.</b> v0.6 copied the alert's title and the case id into the task title. <c>alert-raised</c> carries neither the
/// alert's title nor a milestone's name (PHI minimization), so the v2 title names the severity and the rule; the case is
/// the task's <c>caseId</c>, and a screen shows the alert or the milestone itself through the BFF.
/// </para>
/// </remarks>
public static class AlertTaskPolicy
{
    /// <summary>Returns the task priority of an alert severity: Critical → Urgent, High → High, Medium → Medium, Low → Low (v0.6).</summary>
    /// <param name="severity">The alert's severity.</param>
    /// <returns>The priority.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The severity is not defined.</exception>
    public static TaskPriority PriorityFor(AlertSeverity severity) => severity switch
    {
        AlertSeverity.Critical => TaskPriority.Urgent,
        AlertSeverity.High => TaskPriority.High,
        AlertSeverity.Medium => TaskPriority.Medium,
        AlertSeverity.Low => TaskPriority.Low,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Not an alert severity."),
    };

    /// <summary>Returns whether an alert of a severity gets a task: when it is at least the minimum severity.</summary>
    /// <param name="severity">The alert's severity.</param>
    /// <param name="minimum">The least severe alert that gets a task.</param>
    /// <returns><see langword="true"/> when the alert gets a task.</returns>
    public static bool CreatesTask(AlertSeverity severity, AlertSeverity minimum) => severity >= minimum;

    /// <summary>Returns the task type of an alert kind: a missed milestone gets its own type, a reading or a trend the follow-up type.</summary>
    /// <param name="kind">The alert's kind.</param>
    /// <returns>The task type.</returns>
    public static TaskType TypeFor(AlertKind kind) =>
        kind == AlertKind.MissedMilestone ? TaskType.MissedMilestoneFollowUp : TaskType.AlertFollowUp;

    /// <summary>
    /// Returns the title of an alert's task: <c>Review Critical threshold alert: threshold.oxygen-saturation</c>, or
    /// <c>Follow up on missed milestone</c>. Never more than <see cref="CareTask.MaxTitleLength"/> characters.
    /// </summary>
    /// <param name="alert">The alert.</param>
    /// <returns>The title.</returns>
    public static string TitleFor(SourceAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);

        var title = alert.Kind == AlertKind.MissedMilestone
            ? "Follow up on missed milestone"
            : $"Review {alert.Severity} {KindName(alert.Kind)} alert: {alert.RuleCode ?? "unknown rule"}";
        return title.Length <= CareTask.MaxTitleLength ? title : title[..CareTask.MaxTitleLength];
    }

    /// <summary>Returns the description of an alert's task: what raised the alert and when, never a reading.</summary>
    /// <param name="alert">The alert.</param>
    /// <returns>The description.</returns>
    public static string DescriptionFor(SourceAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);

        var raisedAt = alert.RaisedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return alert.Kind == AlertKind.MissedMilestone
            ? $"Monitoring raised a {alert.Severity} alert on {raisedAt} UTC because a care-plan milestone was missed. "
              + "Contact the patient and catch up on the milestone; completing this task reports the milestone to care management."
            : $"Monitoring raised a {alert.Severity} {KindName(alert.Kind)} alert on {raisedAt} UTC (rule {alert.RuleCode ?? "unknown"}). "
              + "Open the alert for the reading, contact the patient and record what was done.";
    }

    private static string KindName(AlertKind kind) => kind == AlertKind.Trend ? "trend" : "threshold";
}
