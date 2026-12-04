namespace CareManagement.Domain.CarePlans;

/// <summary>The lifecycle states of a <see cref="Milestone"/>. The transitions are listed in the context README.</summary>
public enum MilestoneStatus
{
    /// <summary>Not due yet.</summary>
    Pending,

    /// <summary>The due date has been reached and the milestone is not done.</summary>
    Due,

    /// <summary>Done, by a coordinator or by a completed task or appointment, possibly after it was missed. Terminal.</summary>
    Completed,

    /// <summary>
    /// The due milestone was not done in time. Resolved (terminal for the plan's completion); a coordination task or
    /// appointment that did the follow-up still completes it late (#79).
    /// </summary>
    Missed,

    /// <summary>A coordinator decided the milestone does not apply, with a reason. Terminal.</summary>
    Skipped,
}
