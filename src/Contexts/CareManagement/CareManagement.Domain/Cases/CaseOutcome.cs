namespace CareManagement.Domain.Cases;

/// <summary>Why a case was closed. A coded value, so it can travel in events and reports without free text.</summary>
public enum CaseOutcome
{
    /// <summary>The care plan's goals were met.</summary>
    GoalsMet,

    /// <summary>The patient declined further follow-up.</summary>
    PatientDeclined,

    /// <summary>Follow-up moved to another provider or program.</summary>
    CareTransferred,

    /// <summary>The patient could not be reached.</summary>
    LostToFollowUp,

    /// <summary>The case was opened in error or is a duplicate.</summary>
    AdministrativeClosure,
}
