namespace Monitoring.Contracts;

/// <summary>
/// How urgent an alert is, on the wire, written as its member name, from the least to the most urgent. Adding, removing
/// or renaming a value is a breaking change of every event that uses it (a new event version).
/// </summary>
public enum AlertSeverity
{
    /// <summary>Worth a look at the next routine review.</summary>
    Low,

    /// <summary>Review today.</summary>
    Medium,

    /// <summary>Act today.</summary>
    High,

    /// <summary>Act now. Escalated when nobody acknowledges it within the SLA.</summary>
    Critical,
}
