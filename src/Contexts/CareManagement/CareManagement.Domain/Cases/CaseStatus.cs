namespace CareManagement.Domain.Cases;

/// <summary>The lifecycle states of a <see cref="Case"/>. The transitions are listed in the context README.</summary>
public enum CaseStatus
{
    /// <summary>The case was opened at intake; its care plan is not active yet.</summary>
    Open,

    /// <summary>The care plan is active and the patient is being followed up.</summary>
    Active,

    /// <summary>Follow-up is paused, for example while the patient is away. A reason is recorded.</summary>
    OnHold,

    /// <summary>Follow-up ended with an outcome. Terminal.</summary>
    Closed,

    /// <summary>The patient was readmitted to hospital, which ends this episode of post-discharge care. Terminal.</summary>
    Readmitted,
}
