namespace Coordination.Domain.CareTasks;

/// <summary>
/// How urgent a task is, from the least to the most urgent (the v0.6 values). An alert's severity sets it
/// (<see cref="AlertTaskPolicy.PriorityFor"/>), and it sets the SLA of the due date (<see cref="TaskSlaPolicy"/>).
/// </summary>
public enum TaskPriority
{
    /// <summary>The next routine review.</summary>
    Low,

    /// <summary>Today.</summary>
    Medium,

    /// <summary>Within hours.</summary>
    High,

    /// <summary>Now.</summary>
    Urgent,
}
