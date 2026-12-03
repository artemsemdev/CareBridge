namespace Coordination.Contracts;

/// <summary>
/// How urgent a coordination task is, written as its member name, from the least to the most urgent. The values are the
/// v0.6 ones (docs/architecture/event-contract-policy.md, section 7). Adding, removing or renaming a value is a breaking
/// change of every event that uses it (a new event version).
/// </summary>
public enum TaskPriority
{
    /// <summary>Routine follow-up.</summary>
    Low,

    /// <summary>Follow up today.</summary>
    Medium,

    /// <summary>Follow up within hours.</summary>
    High,

    /// <summary>Act now.</summary>
    Urgent,
}
