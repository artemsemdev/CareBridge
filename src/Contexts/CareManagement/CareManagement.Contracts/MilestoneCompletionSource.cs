namespace CareManagement.Contracts;

/// <summary>
/// What completed a milestone, written as its member name. Adding, removing or renaming a value is a breaking change of
/// <see cref="MilestoneCompleted"/> (a new event version).
/// </summary>
public enum MilestoneCompletionSource
{
    /// <summary>A care coordinator, through the care-management API.</summary>
    Manual,

    /// <summary>A coordination task (<c>carebridge.coordination.task-completed</c>).</summary>
    Task,

    /// <summary>A coordination appointment (<c>carebridge.coordination.appointment-completed</c>).</summary>
    Appointment,
}
