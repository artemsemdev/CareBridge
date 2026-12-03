namespace Monitoring.Api.Features.RaiseAlerts;

/// <summary>
/// The alert lifecycle's settings, bound from <c>Monitoring:Alerts</c> and checked at start-up. The defaults are in
/// <c>appsettings.json</c> as well, so the configuration shows them.
/// </summary>
/// <remarks>Public, like every type in a Wolverine handler's signature: Wolverine compiles that code into another assembly.</remarks>
public sealed class AlertOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Monitoring:Alerts";

    /// <summary>The start-up error when a setting is out of range.</summary>
    public const string ValidationMessage =
        "Monitoring:Alerts is invalid: CriticalAcknowledgementSla must be from 00:00:01 to 1.00:00:00 and DeduplicationWindow from 00:00:01 to 30.00:00:00.";

    /// <summary>
    /// Gets or sets how long a Critical alert may stay Open (unacknowledged) before it is escalated; 1 second to 1 day.
    /// The escalation is scheduled when the alert is raised, so a change applies to alerts raised afterwards.
    /// </summary>
    public TimeSpan CriticalAcknowledgementSla { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Gets or sets the de-duplication window; 1 second to 30 days. A hit of a rule for a case counts as a repeat of the
    /// case's open alert of that rule if it comes at most this long after the alert was raised; a later hit raises a new
    /// alert (Monitoring.Domain's <c>AlertDeduplication</c>).
    /// </summary>
    public TimeSpan DeduplicationWindow { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Checks the settings.</summary>
    /// <returns><see langword="true"/> when every setting is in range.</returns>
    public bool IsValid() =>
        CriticalAcknowledgementSla >= TimeSpan.FromSeconds(1) && CriticalAcknowledgementSla <= TimeSpan.FromDays(1)
        && DeduplicationWindow >= TimeSpan.FromSeconds(1) && DeduplicationWindow <= TimeSpan.FromDays(30);
}
