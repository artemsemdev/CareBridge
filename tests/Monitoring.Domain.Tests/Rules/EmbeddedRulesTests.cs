using System.Globalization;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>
/// The rules that ship in the domain assembly: every definition file is embedded and loaded, and the bands and criteria
/// are the ones the README documents (the legacy evaluator's thresholds, the new diastolic bands and the weight-gain
/// criteria of #70).
/// </summary>
public sealed class EmbeddedRulesTests
{
    private static readonly RuleCatalog Catalog = RuleCatalog.LoadEmbedded();

    /// <summary>
    /// Adding a rule is adding a JSON file: the project embeds Rules/Definitions/*.json through a wildcard and the catalog
    /// loads every embedded definition, so no list of rules exists in code or in the project file.
    /// </summary>
    [Fact]
    public void LoadEmbedded_LoadsEveryDefinitionFileInTheFolder()
    {
        var files = RepositoryPaths.RuleDefinitionFiles.Select(path => Path.GetFileName(path)).ToList();
        var resources = typeof(RuleCatalog).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(RuleCatalog.ResourcePrefix, StringComparison.Ordinal))
            .Select(name => name[RuleCatalog.ResourcePrefix.Length..])
            .Order(StringComparer.Ordinal)
            .ToList();
        var loaded = Catalog.Versions
            .Select(reference => string.Create(CultureInfo.InvariantCulture, $"{reference.Id}.v{reference.Version}.json"))
            .Order(StringComparer.Ordinal)
            .ToList();

        files.ShouldNotBeEmpty();
        resources.ShouldBe(files, "Every definition file must be embedded, and nothing else under the definition prefix.");
        loaded.ShouldBe(files, "The catalog must load every embedded definition.");
    }

    [Fact]
    public void LoadEmbedded_ShipsAThresholdRuleForEveryTypeButWeight_AndTheWeightGainTrend()
    {
        Catalog.ThresholdRules.Select(rule => rule.Reference.ToString()).ShouldBe(
        [
            "threshold.blood-glucose v1",
            "threshold.body-temperature v1",
            "threshold.diastolic-blood-pressure v1",
            "threshold.heart-rate v1",
            "threshold.oxygen-saturation v1",
            "threshold.systolic-blood-pressure v1",
        ]);
        Catalog.TrendRules.Select(rule => rule.Reference.ToString()).ShouldBe(["trend.weight-gain v1"]);

        ObservationType.All.Where(type => Catalog.ThresholdRuleFor(type) is null).ShouldBe([ObservationType.BodyWeight]);
        Catalog.TrendRulesFor(ObservationType.BodyWeight).ShouldHaveSingleItem().Reference.Id.ShouldBe("trend.weight-gain");
        Catalog.TrendRulesFor(ObservationType.HeartRate).ShouldBeEmpty();
        Catalog.ThresholdRules.ShouldAllBe(rule => rule.Reference.Kind == RuleKind.Threshold);
        Catalog.TrendRules.ShouldAllBe(rule => rule.Reference.Kind == RuleKind.Trend);
    }

    /// <summary>The bands, most severe first: the v0.6 ThresholdEvaluator's limits, plus the new diastolic bands.</summary>
    [Theory]
    [InlineData("8480-6", "Critical>180 High>160 Medium>140", 40, 140)]
    [InlineData("8462-4", "Critical>120 High>100 Medium>90", 20, 90)]
    [InlineData("8867-4", "High>120 High<50", 50, 120)]
    [InlineData("59408-5", "Critical<90 High<94", 94, 100)]
    [InlineData("2339-0", "High>300 High<70", 70, 300)]
    [InlineData("8310-5", "Medium>38.5", 30, 38.5)]
    public void ThresholdRule_HasTheDocumentedBands(string code, string bands, double normalLow, double normalHigh)
    {
        var rule = Catalog.ThresholdRuleFor(ObservationType.FromCode(code).ShouldSucceed()).ShouldNotBeNull();

        string.Join(' ', rule.Bands.Select(band => string.Create(
                CultureInfo.InvariantCulture,
                $"{band.Severity}{(band.Direction == ThresholdDirection.Above ? '>' : '<')}{band.Limit}")))
            .ShouldBe(bands);
        rule.NormalLow.ShouldBe((decimal)normalLow);
        rule.NormalHigh.ShouldBe((decimal)normalHigh);
        rule.Title.ShouldNotBeNullOrWhiteSpace();
        rule.Basis.ShouldNotBeNullOrWhiteSpace();
        rule.Bands.ShouldAllBe(band => band.Title.Length > 0);
    }

    [Fact]
    public void WeightGainRule_IsMoreThan2KgIn48Hours_OrMoreThan2Point5KgIn7Days()
    {
        var rule = Catalog.TrendRulesFor(ObservationType.BodyWeight).Single();

        rule.Criteria.Select(criterion => (criterion.Severity, criterion.Window, criterion.RiseAbove)).ShouldBe(
        [
            (Severity.High, TimeSpan.FromHours(48), 2m),
            (Severity.Medium, TimeSpan.FromDays(7), 2.5m),
        ]);
        rule.MaxWindow.ShouldBe(TimeSpan.FromDays(7));
        rule.Title.ShouldNotBeNullOrWhiteSpace();
        rule.Basis.ShouldContain("TE-17");
    }
}
