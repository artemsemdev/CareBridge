namespace Coordination.Domain.CareTasks;

/// <summary>The commands that change a <see cref="CareTask"/>'s status, one per lifecycle method.</summary>
public enum CareTaskAction
{
    /// <summary><see cref="CareTask.Start"/>: Open to InProgress; an unassigned task is assigned to the caller.</summary>
    Start,

    /// <summary><see cref="CareTask.Complete"/>: InProgress to Completed, by the assignee only.</summary>
    Complete,

    /// <summary><see cref="CareTask.Defer"/>: Open or InProgress to Deferred.</summary>
    Defer,

    /// <summary><see cref="CareTask.Reopen"/>: InProgress or Deferred back to Open.</summary>
    Reopen,

    /// <summary><see cref="CareTask.Cancel"/>: Open, InProgress or Deferred to Canceled.</summary>
    Cancel,
}
