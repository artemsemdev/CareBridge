using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Templates;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.TemplateJson;

namespace CareManagement.Domain.Tests.Templates;

/// <summary>Instantiating a template for a discharge, and the template version a plan records.</summary>
public sealed class TemplateInstantiationTests
{
    [Fact]
    public void Instantiate_DueDatesAreTheDischargeDatePlusEachMilestonesOffset()
    {
        var template = CarePlanTemplateCatalog.LoadEmbedded().Fallback;

        var instance = template.Instantiate(Synthetic.Discharge).ShouldSucceed();

        instance.Template.ShouldBe(template.Reference);
        instance.Milestones.Count.ShouldBe(template.Milestones.Count);
        for (var index = 0; index < template.Milestones.Count; index++)
        {
            var expected = template.Milestones[index];
            var actual = instance.Milestones[index];
            actual.Code.ShouldBe(expected.Code);
            actual.Title.ShouldBe(expected.Title);
            actual.Kind.ShouldBe(expected.Kind);
            actual.DueDate.ShouldBe(Synthetic.DischargedOn.AddDays(expected.DueAfterDays));
        }
    }

    [Fact]
    public void Instantiate_DueOnTheDischargeDateAndAYearLater_AreBothAllowed()
    {
        var json = Template("general");
        json["milestones"]![0]!["dueAfterDays"] = 0;
        json["milestones"]![1]!["dueAfterDays"] = MilestoneDefinition.MaxDaysAfterDischarge;

        var instance = Catalog(json).Fallback.Instantiate(Synthetic.Discharge).ShouldSucceed();

        instance.Milestones.Select(milestone => milestone.DueDate)
            .ShouldBe([Synthetic.DischargedOn, Synthetic.DischargedOn.AddDays(365)]);
    }

    [Fact]
    public void Instantiate_ParsedValues_AreTrimmedLikeTheModelTrimsThem()
    {
        var json = Template("general");
        json["title"] = "  Padded title  ";
        json["milestones"]![0]!["title"] = "  Padded milestone  ";

        var template = Catalog(json).Fallback;

        template.Title.ShouldBe("Padded title");
        template.Milestones[0].Title.ShouldBe("Padded milestone");
    }

    [Fact]
    public void Instantiate_NullDischargeDate_Throws()
    {
        var template = Catalog(Template("general")).Fallback;

        Should.Throw<ArgumentNullException>(() => template.Instantiate(null!));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void CreateDraft_RecordsTheTemplateCodeAndVersionOnThePlanAndInItsEvent(int version)
    {
        var catalog = Catalog(Template("general", version: version), Template("copd", version: version, prefixes: ["J44"]));
        var caseId = Guid.CreateVersion7(Synthetic.Now);

        var plan = catalog.LatestTemplates.Single(template => template.Reference.Code == "copd")
            .Instantiate(Synthetic.Discharge).ShouldSucceed()
            .CreateDraft(caseId, Synthetic.Now).ShouldSucceed();

        plan.CaseId.ShouldBe(caseId);
        plan.Status.ShouldBe(CarePlanStatus.Draft);
        plan.Template.Code.ShouldBe("copd");
        plan.Template.Version.ShouldBe(version);
        var drafted = plan.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<CarePlanDrafted>();
        drafted.TemplateCode.ShouldBe("copd");
        drafted.TemplateVersion.ShouldBe(version);
    }

    [Fact]
    public void CreateDraft_ThroughCarePlanDirectly_AcceptsTheInstance()
    {
        var instance = CarePlanTemplateCatalog.LoadEmbedded().LatestTemplates[0].Instantiate(Synthetic.Discharge).ShouldSucceed();

        var plan = CarePlan.CreateDraft(Guid.CreateVersion7(Synthetic.Now), instance.Template, instance.Milestones, Synthetic.Now)
            .ShouldSucceed();

        plan.Template.ShouldBe(instance.Template);
        plan.Milestones.Select(milestone => (milestone.Code, milestone.DueDate))
            .ShouldBe(instance.Milestones.Select(milestone => (milestone.Code, milestone.DueDate)));
    }
}
