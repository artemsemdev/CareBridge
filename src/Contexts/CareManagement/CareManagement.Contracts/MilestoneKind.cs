namespace CareManagement.Contracts;

/// <summary>
/// What kind of follow-up a milestone is, written as its member name: the contract copy of the domain's milestone kind.
/// Adding, removing or renaming a value is a breaking change of <see cref="CarePlanActivated"/> (a new event version).
/// </summary>
public enum MilestoneKind
{
    /// <summary>A call to the patient.</summary>
    PhoneCall,

    /// <summary>An appointment, for example a follow-up visit.</summary>
    Appointment,

    /// <summary>A medication review or reconciliation.</summary>
    MedicationReview,

    /// <summary>Patient education.</summary>
    Education,

    /// <summary>Self-monitoring by the patient, for example daily weights.</summary>
    SelfMonitoring,

    /// <summary>Any other follow-up.</summary>
    Other,
}
