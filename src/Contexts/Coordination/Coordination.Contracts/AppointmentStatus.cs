namespace Coordination.Contracts;

/// <summary>
/// Where a coordination appointment stands, written as its member name (the v0.6 values). Adding, removing or renaming a
/// value is a breaking change of every event that uses it (a new event version).
/// </summary>
public enum AppointmentStatus
{
    /// <summary>Suggested, not confirmed yet.</summary>
    Proposed,

    /// <summary>Confirmed for its time.</summary>
    Booked,

    /// <summary>Took place (terminal).</summary>
    Completed,

    /// <summary>Called off (terminal).</summary>
    Canceled,

    /// <summary>The patient did not attend (terminal).</summary>
    NoShow,
}
