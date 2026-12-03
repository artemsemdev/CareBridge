using System.Globalization;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Policies;
using CareManagement.Domain.Templates;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests.Templates;

/// <summary>The templates that ship in the domain assembly, and how they are found and selected.</summary>
public sealed class EmbeddedTemplatesTests
{
    private static readonly CarePlanTemplateCatalog Catalog = CarePlanTemplateCatalog.LoadEmbedded();

    /// <summary>
    /// Adding a template is adding a JSON file: the project embeds Templates/*.json through a wildcard and the catalog
    /// loads every embedded template resource, so no list of templates exists in code or in the project file.
    /// </summary>
    [Fact]
    public void LoadEmbedded_LoadsEveryTemplateFileInTheTemplatesFolder()
    {
        var files = Directory.GetFiles(RepositoryPaths.TemplatesFolder, "*.json")
            .Select(path => Path.GetFileName(path))
            .Where(name => !name.EndsWith(".schema.json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        var resources = typeof(CarePlanTemplateCatalog).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(CarePlanTemplateCatalog.ResourcePrefix, StringComparison.Ordinal))
            .Select(name => name[CarePlanTemplateCatalog.ResourcePrefix.Length..])
            .Order(StringComparer.Ordinal)
            .ToList();
        var loaded = Catalog.Templates
            .Select(template => string.Create(CultureInfo.InvariantCulture, $"{template.Reference.Code}.v{template.Reference.Version}.json"))
            .Order(StringComparer.Ordinal)
            .ToList();

        files.ShouldNotBeEmpty();
        resources.ShouldBe(files, "Every template file must be embedded, and nothing else under the template prefix.");
        loaded.ShouldBe(files, "The catalog must load every embedded template.");
    }

    [Fact]
    public void LoadEmbedded_ShipsTheGeneralHeartFailureCopdAndPostSurgicalTemplates()
    {
        Catalog.LatestTemplates.Select(template => template.Reference.Code)
            .ShouldBe(["copd", "general", "heart-failure", "post-surgical"]);
        Catalog.Fallback.Reference.Code.ShouldBe(CarePlanTemplateCatalog.FallbackCode);
        Catalog.Fallback.DiagnosisPrefixes.ShouldBeEmpty();
        Catalog.LatestTemplates.ShouldAllBe(template => template.Milestones.Count >= 4 && template.Milestones.Count <= 7);
    }

    [Fact]
    public void GeneralTemplate_KeepsTheV06MilestoneSchedule()
    {
        // v0.6 CarePlanTemplates.GeneralPostDischarge: 48, 72, 168, 336 and 720 hours after discharge.
        Catalog.Fallback.Milestones.Select(milestone => milestone.DueAfterDays).ShouldBe([2, 3, 7, 14, 30]);
    }

    [Theory]
    [InlineData("I50.9", "heart-failure")]
    [InlineData("I50.22", "heart-failure")]
    [InlineData("i509", "heart-failure")]
    [InlineData("I50", "heart-failure")]
    [InlineData("I11.0", "heart-failure")]
    [InlineData("I13.2", "heart-failure")]
    [InlineData("J44.1", "copd")]
    [InlineData("J44.9", "copd")]
    [InlineData("J43.9", "copd")]
    [InlineData("Z48.815", "post-surgical")]
    [InlineData("Z47.1", "post-surgical")]
    [InlineData("T81.41", "post-surgical")]
    [InlineData("I10", "general")]
    [InlineData("I11.9", "general")]
    [InlineData("E11.9", "general")]
    [InlineData("J45.909", "general")]
    [InlineData("Z47.81", "general")]
    [InlineData("T81.10", "general")]
    public void SelectFor_PicksTheTemplateByDiagnosisPrefix(string diagnosis, string expectedCode)
    {
        var template = Catalog.SelectFor(DiagnosisCode.Create(diagnosis).ShouldSucceed());

        template.Reference.Code.ShouldBe(expectedCode);
    }

    /// <summary>Acceptance criterion of #62: a heart-failure diagnosis activates the heart-failure template.</summary>
    [Fact]
    public void HeartFailureDiagnosis_ActivatesAPlanFromTheHeartFailureTemplate()
    {
        var @case = Synthetic.OpenCase();
        @case.PrimaryDiagnosis.Value.ShouldBe("I50.9");

        var template = Catalog.SelectFor(@case.PrimaryDiagnosis);
        var plan = template.Instantiate(@case.DischargeDate).ShouldSucceed().CreateDraft(@case.Id, Synthetic.Now).ShouldSucceed();
        CaseLifecyclePolicy.ActivateCarePlan(@case, plan, Synthetic.Now).ShouldSucceed();

        plan.Status.ShouldBe(CarePlanStatus.Active);
        plan.Template.ShouldBe(TemplateRef.Create("heart-failure", template.Reference.Version).ShouldSucceed());
        plan.Milestones.Select(milestone => milestone.Code).ShouldContain("daily-weight-monitoring");
    }
}
