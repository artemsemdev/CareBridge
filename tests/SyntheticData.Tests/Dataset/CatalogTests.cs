using CareBridge.SyntheticData.Dataset;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Templates;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using SyntheticData.Tests.Support;
using SyntheticVitalSign = CareBridge.SyntheticData.Dataset.VitalSign;

namespace SyntheticData.Tests.Dataset;

/// <summary>
/// The generator references no context, so its codes are literals (#99). These tests hold them to the contexts' own
/// catalogs: care management's templates and outcomes, monitoring's observation types and rules.
/// </summary>
public sealed class CatalogTests
{
    private static readonly CarePlanTemplateCatalog Templates = CarePlanTemplateCatalog.LoadEmbedded();

    private static readonly RuleCatalog Rules = RuleCatalog.LoadEmbedded();

    [Fact]
    public void CarePlanTemplates_AreCareManagementsLatestTemplates()
    {
        CarePlanTemplates.All.Select(template => template.Code).ShouldBe(
            Templates.LatestTemplates.Select(template => template.Reference.Code),
            ignoreOrder: true);

        foreach (var template in CarePlanTemplates.All)
        {
            var catalog = Templates.LatestTemplates.Single(candidate => candidate.Reference.Code == template.Code);
            template.DiagnosisPrefixes.ShouldBe(catalog.DiagnosisPrefixes, ignoreOrder: true);
            template.Milestones.Select(milestone => (milestone.Code, milestone.DueAfterDays, milestone.IsAppointment)).ShouldBe(
                catalog.Milestones.Select(milestone => (milestone.Code, milestone.DueAfterDays, milestone.Kind == MilestoneKind.Appointment)));
        }
    }

    [Fact]
    public void EveryDiagnosis_SelectsTheTemplateIntakeSelects()
    {
        foreach (var patient in Datasets.Default.Patients)
        {
            var diagnosis = DiagnosisCode.Create(patient.Diagnosis).Value.ShouldBeOfType<DiagnosisCode>();
            Templates.SelectFor(diagnosis).Reference.Code.ShouldBe(patient.TemplateCode, patient.PatientRef);
            CarePlanTemplates.SelectFor(patient.Diagnosis).Code.ShouldBe(patient.TemplateCode, patient.PatientRef);
        }
    }

    [Fact]
    public void EveryMilestone_IsTheTemplatesOwn_InOrder_WithItsDueDate()
    {
        foreach (var patient in Datasets.Default.Patients)
        {
            var template = CarePlanTemplates.All.Single(candidate => candidate.Code == patient.TemplateCode);
            patient.Milestones.Select(milestone => (milestone.Code, milestone.DueDate)).ShouldBe(
                template.Milestones.Select(milestone => (milestone.Code, patient.DischargeDate.AddDays(milestone.DueAfterDays))));
        }
    }

    [Fact]
    public void VitalSigns_AreMonitoringsObservationTypes()
    {
        foreach (var sign in SyntheticVitalSign.All)
        {
            var type = ObservationType.FromCode(sign.Code).Value.ShouldBeOfType<ObservationType>();
            type.Unit.ShouldBe(sign.Unit);
        }
    }

    [Fact]
    public void VitalSignLimits_AreMonitoringsThresholds()
    {
        foreach (var sign in SyntheticVitalSign.All)
        {
            var type = ObservationType.FromCode(sign.Code).Value.ShouldBeOfType<ObservationType>();
            var rule = Rules.ThresholdRuleFor(type);
            if (rule is null)
            {
                sign.ShouldSatisfyAllConditions(() => sign.AlertBelow.ShouldBeNull(), () => sign.AlertAbove.ShouldBeNull());
                continue;
            }

            var below = rule.Bands.Where(band => band.Direction == ThresholdDirection.Below).Select(band => (decimal?)band.Limit).Max();
            var above = rule.Bands.Where(band => band.Direction == ThresholdDirection.Above).Select(band => (decimal?)band.Limit).Min();
            sign.AlertBelow.ShouldBe(below, sign.Code);
            sign.AlertAbove.ShouldBe(above, sign.Code);
        }
    }

    [Fact]
    public void WeightGainLimits_AreMonitoringsTrendRule()
    {
        var rule = Rules.TrendRulesFor(ObservationType.BodyWeight).ShouldHaveSingleItem();

        rule.Reference.Id.ShouldBe("trend.weight-gain");
        rule.Criteria.Single(criterion => criterion.Window == TimeSpan.FromHours(48)).RiseAbove.ShouldBe(SyntheticVitalSign.WeightGainWithin48Hours);
        rule.Criteria.Single(criterion => criterion.Window == TimeSpan.FromDays(7)).RiseAbove.ShouldBe(SyntheticVitalSign.WeightGainWithin7Days);
    }

    [Fact]
    public void EveryEpisodeRule_IsInMonitoringsCatalog_ForItsReadings()
    {
        var ruleIds = Rules.ThresholdRules.Select(rule => (rule.Reference.Id, rule.ObservationType.Code))
            .Concat(Rules.TrendRules.Select(rule => (rule.Reference.Id, rule.ObservationType.Code)))
            .ToHashSet();

        foreach (var episode in Datasets.Default.Patients.SelectMany(patient => patient.Episodes))
        {
            ruleIds.ShouldContain((episode.RuleId, episode.Code));
        }
    }

    [Fact]
    public void ClosedOutcomes_AreCareManagementsOutcomes()
    {
        var names = Enum.GetNames<CaseOutcome>().Select(name => char.ToLowerInvariant(name[0]) + name[1..]).ToHashSet(StringComparer.Ordinal);

        foreach (var seed in new[] { DemoDatasetGenerator.DefaultSeed, 1, 2, 3 })
        {
            var closed = DemoDatasetGenerator.Generate(seed, Datasets.Today).Patients.Where(patient => patient.Outcome.Status == CaseEnd.Closed);
            closed.ShouldAllBe(patient => patient.Outcome.ClosedOutcome != null && names.Contains(patient.Outcome.ClosedOutcome));
        }
    }
}
