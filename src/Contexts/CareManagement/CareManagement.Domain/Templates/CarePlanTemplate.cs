using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Templates;

/// <summary>
/// One version of a care plan template: the milestones a plan starts with, each due a number of days after
/// discharge, and the diagnosis code prefixes that select it. Templates are data (<c>Templates/*.json</c>) and come
/// only from <see cref="CarePlanTemplateCatalog"/>, which validates them when it loads them.
/// </summary>
public sealed class CarePlanTemplate
{
    /// <summary>The maximum length of a template title, after trimming.</summary>
    public const int MaxTitleLength = 200;

    internal CarePlanTemplate(
        TemplateRef reference,
        string title,
        IReadOnlyList<string> diagnosisPrefixes,
        IReadOnlyList<TemplateMilestone> milestones)
    {
        Reference = reference;
        Title = title;
        DiagnosisPrefixes = diagnosisPrefixes;
        Milestones = milestones;
    }

    /// <summary>Gets the template's code and version, for example <c>heart-failure@1</c>. Plans record it.</summary>
    public TemplateRef Reference { get; }

    /// <summary>Gets the display title, for example "Heart failure post-discharge follow-up".</summary>
    public string Title { get; }

    /// <summary>
    /// Gets the ICD-10-CM code prefixes, in dotted form, that select this template, for example <c>I50</c>. Empty
    /// for the fallback template.
    /// </summary>
    public IReadOnlyList<string> DiagnosisPrefixes { get; }

    /// <summary>Gets the milestones in the order of the template file; at least one.</summary>
    public IReadOnlyList<TemplateMilestone> Milestones { get; }

    /// <summary>
    /// Instantiates the template for a discharge: the template reference and one <see cref="MilestoneDefinition"/>
    /// per milestone, due <see cref="TemplateMilestone.DueAfterDays"/> days after the discharge date. The result is
    /// ready for <see cref="CarePlan.CreateDraft"/> (or <see cref="CarePlanTemplateInstance.CreateDraft"/>), which
    /// records the template version on the plan.
    /// </summary>
    /// <param name="dischargeDate">The case's discharge date.</param>
    /// <returns>
    /// The instance, or the <see cref="DomainError.ValidationFailed"/> of <see cref="MilestoneDefinition"/>. A template
    /// from the catalog was checked against the same rules when it was loaded, so it always instantiates.
    /// </returns>
    public Result<CarePlanTemplateInstance> Instantiate(DischargeDate dischargeDate)
    {
        ArgumentNullException.ThrowIfNull(dischargeDate);

        var definitions = new List<MilestoneDefinition>(Milestones.Count);
        foreach (var milestone in Milestones)
        {
            var definition = MilestoneDefinition.DueAfterDischarge(
                milestone.Code,
                milestone.Title,
                milestone.Kind,
                dischargeDate,
                milestone.DueAfterDays);
            if (definition.Value is not MilestoneDefinition valid)
            {
                return definition.Error!;
            }

            definitions.Add(valid);
        }

        return new CarePlanTemplateInstance(Reference, definitions.AsReadOnly());
    }

    /// <inheritdoc/>
    public override string ToString() => Reference.ToString();
}
