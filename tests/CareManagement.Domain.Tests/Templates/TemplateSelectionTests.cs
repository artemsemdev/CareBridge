using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Templates;
using CareManagement.Domain.Tests.Support;
using static CareManagement.Domain.Tests.Support.TemplateJson;

namespace CareManagement.Domain.Tests.Templates;

/// <summary>Selection and versioning rules, on synthetic catalogs.</summary>
public sealed class TemplateSelectionTests
{
    [Theory]
    [InlineData("I50.22", "hf-systolic")]
    [InlineData("I50.21", "hf-systolic")]
    [InlineData("I50.2", "hf-systolic")]
    [InlineData("I50.9", "hf-any")]
    [InlineData("I50.30", "hf-any")]
    [InlineData("I50", "hf-any")]
    [InlineData("I51.9", "general")]
    public void SelectFor_LongestMatchingPrefixWins(string diagnosis, string expectedCode)
    {
        var catalog = Catalog(
            Template("general"),
            Template("hf-any", prefixes: ["I50"]),
            Template("hf-systolic", prefixes: ["I50.2"]));

        catalog.SelectFor(Diagnosis(diagnosis)).Reference.Code.ShouldBe(expectedCode);
    }

    [Fact]
    public void SelectFor_ShortPrefix_MatchesAWholeChapterButLosesToLongerOnes()
    {
        var catalog = Catalog(
            Template("general"),
            Template("respiratory", prefixes: ["J"]),
            Template("copd", prefixes: ["J44"]));

        catalog.SelectFor(Diagnosis("J45.909")).Reference.Code.ShouldBe("respiratory");
        catalog.SelectFor(Diagnosis("J44.1")).Reference.Code.ShouldBe("copd");
        catalog.SelectFor(Diagnosis("K21.9")).Reference.Code.ShouldBe("general");
    }

    [Fact]
    public void SelectFor_NoTemplateClaimsTheDiagnosis_ReturnsTheFallback()
    {
        var catalog = Catalog(Template("general"), Template("copd", prefixes: ["J44"]));

        catalog.SelectFor(Diagnosis("E11.9")).ShouldBeSameAs(catalog.Fallback);
    }

    [Fact]
    public void SelectFor_UsesTheHighestVersion()
    {
        var catalog = Catalog(
            Template("general"),
            Template("copd", version: 1, prefixes: ["J44"]),
            Template("copd", version: 3, prefixes: ["J44"], milestones: 4),
            Template("copd", version: 2, prefixes: ["J44"]));

        var template = catalog.SelectFor(Diagnosis("J44.1"));

        template.Reference.ShouldBe(Ref("copd", 3));
        template.Milestones.Count.ShouldBe(4);
    }

    [Fact]
    public void Fallback_IsTheHighestVersionOfGeneral()
    {
        var catalog = Catalog(Template("general", version: 2), Template("general", version: 1));

        catalog.Fallback.Reference.ShouldBe(Ref("general", 2));
        catalog.SelectFor(Diagnosis("E11.9")).Reference.ShouldBe(Ref("general", 2));
    }

    [Fact]
    public void SelectFor_OnlyTheLatestVersionsPrefixesCount()
    {
        // Version 1 claimed J44 and J43; version 2 dropped J43, so J43 now falls back and may be claimed elsewhere.
        var catalog = Catalog(
            Template("general"),
            Template("copd", version: 1, prefixes: ["J43", "J44"]),
            Template("copd", version: 2, prefixes: ["J44"]),
            Template("emphysema", prefixes: ["J43"]));

        catalog.SelectFor(Diagnosis("J44.1")).Reference.ShouldBe(Ref("copd", 2));
        catalog.SelectFor(Diagnosis("J43.9")).Reference.ShouldBe(Ref("emphysema", 1));
    }

    [Fact]
    public void Templates_ListEveryVersionByCodeThenVersion_LatestTemplatesOnlyTheHighest()
    {
        var catalog = Catalog(
            Template("general"),
            Template("copd", version: 2, prefixes: ["J44"]),
            Template("copd", version: 1, prefixes: ["J44"]));

        catalog.Templates.Select(template => template.ToString()).ShouldBe(["copd@1", "copd@2", "general@1"]);
        catalog.LatestTemplates.Select(template => template.ToString()).ShouldBe(["copd@2", "general@1"]);
    }

    [Fact]
    public void Find_OlderVersion_ReturnsThatVersionForAnExistingPlan()
    {
        var catalog = Catalog(
            Template("general"),
            Template("copd", version: 1, prefixes: ["J44"], milestones: 2),
            Template("copd", version: 2, prefixes: ["J44"], milestones: 3));

        var template = catalog.Find(Ref("copd", 1)).ShouldSucceed();

        template.Reference.ShouldBe(Ref("copd", 1));
        template.Milestones.Count.ShouldBe(2);
    }

    [Fact]
    public void Find_ThePlansRecordedReference_ReturnsTheTemplateItCameFrom()
    {
        var catalog = Catalog(Template("general"), Template("general", version: 2, milestones: 3));
        var plan = catalog.Find(Ref("general", 1)).ShouldSucceed()
            .Instantiate(Synthetic.Discharge).ShouldSucceed()
            .CreateDraft(Guid.CreateVersion7(Synthetic.Now), Synthetic.Now).ShouldSucceed();

        catalog.Find(plan.Template).ShouldSucceed().Milestones.Select(milestone => milestone.Code)
            .ShouldBe(plan.Milestones.Select(milestone => milestone.Code));
    }

    [Theory]
    [InlineData("copd", 3)]
    [InlineData("asthma", 1)]
    public void Find_UnknownVersion_ReturnsValidationFailed(string code, int version)
    {
        var catalog = Catalog(Template("general"), Template("copd", prefixes: ["J44"]));

        catalog.Find(Ref(code, version)).ShouldFailWith<DomainError.ValidationFailed>().Field.ShouldBe("template");
    }

    [Fact]
    public void NullArguments_Throw()
    {
        var catalog = Catalog(Template("general"));

        Should.Throw<ArgumentNullException>(() => catalog.SelectFor(null!));
        Should.Throw<ArgumentNullException>(() => catalog.Find(null!));
        Should.Throw<ArgumentNullException>(() => CarePlanTemplateCatalog.Load(null!));
        Should.Throw<ArgumentNullException>(() => CarePlanTemplateCatalog.Load([null!]));
    }

    private static DiagnosisCode Diagnosis(string code) => DiagnosisCode.Create(code).ShouldSucceed();

    private static TemplateRef Ref(string code, int version) => TemplateRef.Create(code, version).ShouldSucceed();
}
