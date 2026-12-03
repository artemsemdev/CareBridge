using CareManagement.Domain.CarePlans;

namespace CareManagement.Domain.Templates;

/// <summary>
/// A milestone as a template defines it: a code, a title, a kind and an offset in days from the discharge date.
/// <see cref="CarePlanTemplate.Instantiate"/> turns it into a <see cref="MilestoneDefinition"/> with a due date.
/// </summary>
public sealed class TemplateMilestone
{
    internal TemplateMilestone(string code, string title, MilestoneKind kind, int dueAfterDays)
    {
        Code = code;
        Title = title;
        Kind = kind;
        DueAfterDays = dueAfterDays;
    }

    /// <summary>Gets the milestone code, lower-case kebab-case and unique within the template.</summary>
    public string Code { get; }

    /// <summary>Gets the display title.</summary>
    public string Title { get; }

    /// <summary>Gets the kind of follow-up.</summary>
    public MilestoneKind Kind { get; }

    /// <summary>Gets the number of days after discharge the milestone falls due, 0 to 365.</summary>
    public int DueAfterDays { get; }
}
