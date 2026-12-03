using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Templates;

/// <summary>
/// A template instantiated for one discharge (<see cref="CarePlanTemplate.Instantiate"/>): the template version and
/// its milestones with due dates, the two arguments <see cref="CarePlan.CreateDraft"/> takes.
/// </summary>
public sealed class CarePlanTemplateInstance
{
    internal CarePlanTemplateInstance(TemplateRef template, IReadOnlyList<MilestoneDefinition> milestones)
    {
        Template = template;
        Milestones = milestones;
    }

    /// <summary>Gets the code and version of the template the milestones come from.</summary>
    public TemplateRef Template { get; }

    /// <summary>Gets the milestones with their due dates, in the order of the template.</summary>
    public IReadOnlyList<MilestoneDefinition> Milestones { get; }

    /// <summary>Creates a draft care plan from this instance; the plan records <see cref="Template"/>.</summary>
    /// <param name="caseId">The case the plan is for.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The draft plan, or <see cref="DomainError.ValidationFailed"/>.</returns>
    public Result<CarePlan> CreateDraft(Guid caseId, DateTimeOffset now) =>
        CarePlan.CreateDraft(caseId, Template, Milestones, now);
}
