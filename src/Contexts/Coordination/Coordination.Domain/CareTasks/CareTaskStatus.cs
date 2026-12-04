namespace Coordination.Domain.CareTasks;

/// <summary>
/// Where a <see cref="CareTask"/> stands: Open → InProgress → Completed, with Deferred and Canceled on the side
/// (<see cref="CareTask.TargetStatus"/> is the state machine). Completed and Canceled are terminal.
/// </summary>
public enum CareTaskStatus
{
    /// <summary>Created and waiting in the queue, assigned or not.</summary>
    Open,

    /// <summary>The assignee is working on it. Only an InProgress task can be completed.</summary>
    InProgress,

    /// <summary>Done. Terminal; publishes <c>task-completed</c>, which may complete a care-plan milestone.</summary>
    Completed,

    /// <summary>Cannot be done now (the patient is unreachable, waiting on a result). Reopen it to work on it again.</summary>
    Deferred,

    /// <summary>No longer needed, for example created by mistake. Terminal.</summary>
    Canceled,
}
