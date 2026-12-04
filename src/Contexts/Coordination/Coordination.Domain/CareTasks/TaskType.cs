namespace Coordination.Domain.CareTasks;

/// <summary>Why a task exists. Its code (<see cref="TaskTypeCodes"/>) is what <c>task-created</c> publishes.</summary>
public enum TaskType
{
    /// <summary>Follow up on a threshold or trend alert from monitoring.</summary>
    AlertFollowUp,

    /// <summary>Follow up on a missed care-plan milestone, raised as an alert by monitoring; carries the milestone id.</summary>
    MissedMilestoneFollowUp,

    /// <summary>Created by a coordinator.</summary>
    Manual,
}

/// <summary>
/// The documented code set of task types on the wire (<c>taskTypeCode</c> of <c>task-created</c>): a string code rather
/// than an enum, so a new type (#78 may add follow-ups of missed appointments) is an additive change of the code set and
/// not a breaking change of the contract (docs/architecture/event-contract-policy.md, section 3).
/// </summary>
public static class TaskTypeCodes
{
    /// <summary>The code of <see cref="TaskType.AlertFollowUp"/>.</summary>
    public const string AlertFollowUp = "alert-follow-up";

    /// <summary>The code of <see cref="TaskType.MissedMilestoneFollowUp"/>.</summary>
    public const string MissedMilestoneFollowUp = "missed-milestone-follow-up";

    /// <summary>The code of <see cref="TaskType.Manual"/>.</summary>
    public const string Manual = "manual";

    /// <summary>Returns the code of a task type.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The code.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The type is not defined.</exception>
    public static string CodeOf(TaskType type) => type switch
    {
        TaskType.AlertFollowUp => AlertFollowUp,
        TaskType.MissedMilestoneFollowUp => MissedMilestoneFollowUp,
        TaskType.Manual => Manual,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a task type."),
    };
}
