namespace Monitoring.Domain.Alerts;

/// <summary>Where an <see cref="Alert"/> stands in its lifecycle: Open → Acknowledged → Resolved, or Open → Resolved.</summary>
public enum AlertStatus
{
    /// <summary>Raised and not yet looked at. A Critical alert in this status is escalated after the acknowledgement SLA.</summary>
    Open,

    /// <summary>Someone with <c>alerts.triage</c> took it on.</summary>
    Acknowledged,

    /// <summary>Closed with a resolution note. Terminal.</summary>
    Resolved,
}
