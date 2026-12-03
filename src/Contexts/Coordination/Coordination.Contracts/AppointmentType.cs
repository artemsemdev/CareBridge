namespace Coordination.Contracts;

/// <summary>
/// The kind of an appointment, written as its member name. The starting values are the v0.6 ones
/// (docs/architecture/event-contract-policy.md, section 7). Adding, removing or renaming a value is a breaking change of
/// every event that uses it (a new event version).
/// </summary>
public enum AppointmentType
{
    /// <summary>A follow-up visit.</summary>
    FollowUp,

    /// <summary>Lab work.</summary>
    LabWork,

    /// <summary>A specialist visit.</summary>
    Specialist,
}
