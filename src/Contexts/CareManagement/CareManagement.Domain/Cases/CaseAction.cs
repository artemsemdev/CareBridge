namespace CareManagement.Domain.Cases;

/// <summary>The commands that change a <see cref="Case"/>'s status, one per <see cref="Case"/> method.</summary>
public enum CaseAction
{
    /// <summary><see cref="Case.Activate"/>: Open to Active, when the case's care plan is activated.</summary>
    Activate,

    /// <summary><see cref="Case.PutOnHold"/>: Active to OnHold, with a reason.</summary>
    PutOnHold,

    /// <summary><see cref="Case.Resume"/>: OnHold to Active.</summary>
    Resume,

    /// <summary><see cref="Case.Close"/>: Open, Active or OnHold to Closed, with an outcome.</summary>
    Close,

    /// <summary><see cref="Case.MarkReadmitted"/>: Active or OnHold to Readmitted.</summary>
    MarkReadmitted,
}
