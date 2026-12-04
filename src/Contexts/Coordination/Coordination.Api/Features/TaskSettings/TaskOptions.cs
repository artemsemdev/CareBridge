using Coordination.Domain.CareTasks;

namespace Coordination.Api.Features.TaskSettings;

/// <summary>
/// The task settings, bound from <c>Coordination:Tasks</c> and checked at start-up. The defaults are in
/// <c>appsettings.json</c> as well, so the configuration shows them.
/// </summary>
/// <remarks>
/// <para>
/// <b>SLAs.</b> A task is due its priority's SLA after it starts counting: the alert's raise time for an alert's task, the
/// creation time for a manual task without a due date of its own. The defaults, Urgent 1 hour, High 4 hours, Medium 24
/// hours and Low 72 hours, follow the alert severities they come from (a Critical alert is acted on now, a High one within
/// hours, a Medium one today, a Low one at the next routine review). A more urgent priority may never have a longer SLA.
/// </para>
/// <para>Public, like every type in a Wolverine handler's signature: Wolverine compiles that code into another assembly.</para>
/// </remarks>
public sealed class TaskOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Coordination:Tasks";

    /// <summary>The start-up error when a setting is out of range.</summary>
    public const string ValidationMessage =
        "Coordination:Tasks is invalid: the SLAs must be positive, at most 30 days, and no longer for a more urgent priority "
        + "(UrgentSla <= HighSla <= MediumSla <= LowSla); MinimumAlertSeverity must be Low, Medium, High or Critical; and "
        + "DueSoonWindow must be from 00:01:00 to 7.00:00:00.";

    /// <summary>Gets or sets the SLA of an Urgent task (from a Critical alert).</summary>
    public TimeSpan UrgentSla { get; set; } = TaskSlaPolicy.Default.Urgent;

    /// <summary>Gets or sets the SLA of a High task.</summary>
    public TimeSpan HighSla { get; set; } = TaskSlaPolicy.Default.High;

    /// <summary>Gets or sets the SLA of a Medium task.</summary>
    public TimeSpan MediumSla { get; set; } = TaskSlaPolicy.Default.Medium;

    /// <summary>Gets or sets the SLA of a Low task.</summary>
    public TimeSpan LowSla { get; set; } = TaskSlaPolicy.Default.Low;

    /// <summary>
    /// Gets or sets the least severe alert that gets a task. Low by default: every alert gets one, as in v0.6. Raise it to
    /// keep less severe alerts in monitoring's triage queue only.
    /// </summary>
    public AlertSeverity MinimumAlertSeverity { get; set; } = AlertSeverity.Low;

    /// <summary>
    /// Gets or sets how far ahead <c>GET /api/v1/tasks:summarize</c> counts a task as due soon; 1 minute to 7 days.
    /// </summary>
    public TimeSpan DueSoonWindow { get; set; } = TimeSpan.FromHours(4);

    /// <summary>Gets the SLAs as the domain's policy.</summary>
    public TaskSlaPolicy Sla => new(UrgentSla, HighSla, MediumSla, LowSla);

    /// <summary>Checks the settings.</summary>
    /// <returns><see langword="true"/> when every setting is in range.</returns>
    public bool IsValid() =>
        Sla.IsValid
        && LowSla <= TimeSpan.FromDays(30)
        && Enum.IsDefined(MinimumAlertSeverity)
        && DueSoonWindow >= TimeSpan.FromMinutes(1) && DueSoonWindow <= TimeSpan.FromDays(7);
}
