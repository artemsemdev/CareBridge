namespace CareManagement.Domain.CarePlans;

/// <summary>The lifecycle states of a <see cref="CarePlan"/>. The transitions are listed in the context README.</summary>
public enum CarePlanStatus
{
    /// <summary>Created from a template; milestones are fixed but nothing is tracked yet.</summary>
    Draft,

    /// <summary>Milestones are being tracked.</summary>
    Active,

    /// <summary>Every milestone reached a terminal status while the plan was active. Terminal.</summary>
    Completed,

    /// <summary>The plan was stopped, by a coordinator or because its case ended. Terminal.</summary>
    Canceled,
}
