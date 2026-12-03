namespace Coordination.Domain.CareTasks;

/// <summary>
/// How long a task of each priority may take: its due date is the start of the clock plus the SLA of its priority. For a
/// task created from an alert the clock starts when monitoring raised the alert, so a late delivery does not extend it;
/// for a manual task without a due date of its own, when the task is created.
/// </summary>
/// <remarks>
/// v0.6 had no SLA (its tasks had no due date). The defaults (<see cref="Default"/>) follow the meaning monitoring gives
/// each alert severity, through the v0.6 severity-to-priority mapping (<see cref="AlertTaskPolicy.PriorityFor"/>):
/// Critical "act now" → Urgent, 1 hour; High "act today" → High, 4 hours; Medium "review today" → Medium, 24 hours;
/// Low "the next routine review" → Low, 72 hours. The API binds them from <c>Coordination:Tasks:Sla</c>.
/// </remarks>
/// <param name="Urgent">The SLA of an Urgent task.</param>
/// <param name="High">The SLA of a High task.</param>
/// <param name="Medium">The SLA of a Medium task.</param>
/// <param name="Low">The SLA of a Low task.</param>
public sealed record TaskSlaPolicy(TimeSpan Urgent, TimeSpan High, TimeSpan Medium, TimeSpan Low)
{
    /// <summary>Gets the default SLAs: Urgent 1 hour, High 4 hours, Medium 24 hours, Low 72 hours.</summary>
    public static TaskSlaPolicy Default { get; } = new(TimeSpan.FromHours(1), TimeSpan.FromHours(4), TimeSpan.FromHours(24), TimeSpan.FromHours(72));

    /// <summary>
    /// Gets a value indicating whether the SLAs make sense: every one positive, and a more urgent priority never given
    /// more time than a less urgent one.
    /// </summary>
    public bool IsValid =>
        Urgent > TimeSpan.Zero && Urgent <= High && High <= Medium && Medium <= Low;

    /// <summary>Gets the SLA of a priority.</summary>
    /// <param name="priority">The priority.</param>
    /// <returns>How long a task of that priority may take.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not defined.</exception>
    public TimeSpan For(TaskPriority priority) => priority switch
    {
        TaskPriority.Urgent => Urgent,
        TaskPriority.High => High,
        TaskPriority.Medium => Medium,
        TaskPriority.Low => Low,
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Not a task priority."),
    };

    /// <summary>Gets the due date of a task of a priority whose clock starts at <paramref name="from"/>.</summary>
    /// <param name="priority">The priority.</param>
    /// <param name="from">When the clock starts.</param>
    /// <returns>The due date.</returns>
    public DateTimeOffset DueAt(TaskPriority priority, DateTimeOffset from) => from + For(priority);
}
