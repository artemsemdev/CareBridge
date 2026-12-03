namespace CareManagement.Domain.CarePlans;

/// <summary>What kind of follow-up a <see cref="Milestone"/> asks for.</summary>
public enum MilestoneKind
{
    /// <summary>A phone call with the patient, for example within 48 hours of discharge.</summary>
    PhoneCall,

    /// <summary>A follow-up appointment with a clinician.</summary>
    Appointment,

    /// <summary>A review and reconciliation of the patient's medications.</summary>
    MedicationReview,

    /// <summary>Education about the condition, warning signs or self-care.</summary>
    Education,

    /// <summary>Readings the patient takes at home, such as weight or blood pressure.</summary>
    SelfMonitoring,

    /// <summary>Anything else the template defines.</summary>
    Other,
}
