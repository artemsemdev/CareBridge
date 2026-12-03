namespace CareManagement.Contracts;

/// <summary>
/// The status of a case on the wire, written as its member name: the contract copy of the domain's case status. Adding,
/// removing or renaming a value is a breaking change of every event that uses it (a new event version).
/// </summary>
public enum CaseStatus
{
    /// <summary>Opened at intake; its care plan is not active yet.</summary>
    Open,

    /// <summary>Follow-up is under way: the care plan is active.</summary>
    Active,

    /// <summary>Follow-up is paused; milestones keep falling due.</summary>
    OnHold,

    /// <summary>Closed with an outcome. Terminal.</summary>
    Closed,

    /// <summary>The patient was readmitted. Terminal.</summary>
    Readmitted,
}
