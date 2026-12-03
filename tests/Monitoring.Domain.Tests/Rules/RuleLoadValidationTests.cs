using System.Text.Json.Nodes;
using Monitoring.Domain.Rules;
using static Monitoring.Domain.Tests.Support.RuleJson;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>
/// A broken rule definition fails the load, with a message that names the file, the property and the problem. The broken
/// definitions are synthetic and supplied by the tests, so the product assembly embeds only real rules.
/// </summary>
public sealed class RuleLoadValidationTests
{
    /// <summary>Breaks a valid threshold rule <c>threshold.broken</c> v1 (heart rate) in one way each.</summary>
    private static readonly Dictionary<string, Action<JsonObject>> ThresholdBreakages = new()
    {
        ["id-missing"] = rule => rule.Remove("id"),
        ["id-without-kind"] = rule => rule["id"] = "threshold-broken",
        ["id-unknown-kind"] = rule => rule["id"] = "alarm.broken",
        ["id-upper-case"] = rule => rule["id"] = "threshold.Broken",
        ["id-too-long"] = rule => rule["id"] = "threshold." + new string('b', 55),
        ["version-missing"] = rule => rule.Remove("version"),
        ["version-zero"] = rule => rule["version"] = 0,
        ["title-missing"] = rule => rule.Remove("title"),
        ["title-blank"] = rule => rule["title"] = "   ",
        ["title-too-long"] = rule => rule["title"] = new string('t', 201),
        ["basis-missing"] = rule => rule.Remove("basis"),
        ["basis-too-long"] = rule => rule["basis"] = new string('b', 501),
        ["code-missing"] = rule => rule.Remove("observationCode"),
        ["code-unknown"] = rule => rule["observationCode"] = "2708-6",
        ["bands-missing"] = rule => rule.Remove("bands"),
        ["bands-empty"] = rule => rule["bands"] = new JsonArray(),
        ["bands-too-many"] = rule => rule["bands"] = new JsonArray([.. Enumerable.Range(0, 11).Select(index => Band("High", above: 100 + index))]),
        ["band-null"] = rule => Bands(rule).Insert(1, null),
        ["band-severity-missing"] = rule => FirstBand(rule).Remove("severity"),
        ["band-severity-unknown"] = rule => FirstBand(rule)["severity"] = "Severe",
        ["band-severity-lower-case"] = rule => FirstBand(rule)["severity"] = "medium",
        ["band-title-missing"] = rule => FirstBand(rule).Remove("title"),
        ["band-without-limit"] = rule => FirstBand(rule).Remove("above"),
        ["band-with-both-limits"] = rule => FirstBand(rule)["below"] = 40,
        ["band-limit-three-decimals"] = rule => FirstBand(rule)["above"] = 100.125m,
        ["band-limit-at-plausible-maximum"] = rule => FirstBand(rule)["above"] = 300,
        ["band-limit-below-plausible-minimum"] = rule => Bands(rule)[2]!["below"] = 15,
        ["bands-same-limit"] = rule => Bands(rule)[1]!["above"] = 100,
        ["bands-not-more-severe-outwards"] = rule => Bands(rule)[1]!["severity"] = "Medium",
        ["bands-less-severe-outwards-below"] = rule => Bands(rule).Add(Band("Medium", below: 40)),
        ["bands-overlap"] = rule => Bands(rule)[2]!["below"] = 110,
        ["criteria-on-a-threshold-rule"] = rule => rule["criteria"] = new JsonArray(Criterion("High", 24, 1)),
        ["unknown-property"] = rule => rule["colour"] = "red",
    };

    /// <summary>Breaks a valid trend rule <c>trend.broken</c> v1 (body weight) in one way each.</summary>
    private static readonly Dictionary<string, Action<JsonObject>> TrendBreakages = new()
    {
        ["criteria-missing"] = rule => rule.Remove("criteria"),
        ["criteria-empty"] = rule => rule["criteria"] = new JsonArray(),
        ["criteria-too-many"] = rule => rule["criteria"] = new JsonArray([.. Enumerable.Range(1, 11).Select(hours => Criterion("High", hours, 1))]),
        ["criterion-null"] = rule => Criteria(rule).Insert(0, null),
        ["criterion-severity-missing"] = rule => FirstCriterion(rule).Remove("severity"),
        ["criterion-title-blank"] = rule => FirstCriterion(rule)["title"] = "",
        ["criterion-window-missing"] = rule => FirstCriterion(rule).Remove("windowHours"),
        ["criterion-window-zero"] = rule => FirstCriterion(rule)["windowHours"] = 0,
        ["criterion-window-beyond-30-days"] = rule => FirstCriterion(rule)["windowHours"] = 721,
        ["criterion-rise-missing"] = rule => FirstCriterion(rule).Remove("riseAbove"),
        ["criterion-rise-zero"] = rule => FirstCriterion(rule)["riseAbove"] = 0,
        ["criterion-rise-negative"] = rule => FirstCriterion(rule)["riseAbove"] = -1,
        ["criterion-rise-three-decimals"] = rule => FirstCriterion(rule)["riseAbove"] = 1.125m,
        ["criterion-rise-wider-than-the-range"] = rule => FirstCriterion(rule)["riseAbove"] = 330,
        ["criteria-same-window"] = rule => Criteria(rule)[1]!["windowHours"] = 24,
        ["bands-on-a-trend-rule"] = rule => rule["bands"] = new JsonArray(Band("High", above: 100)),
    };

    [Theory]
    [InlineData("id-missing", "id: The property is required.")]
    [InlineData("id-without-kind", "id: A rule id is 'threshold.' or 'trend.'")]
    [InlineData("id-unknown-kind", "id: A rule id is 'threshold.' or 'trend.'")]
    [InlineData("id-upper-case", "id: A rule id is 'threshold.' or 'trend.'")]
    [InlineData("id-too-long", "id: A rule id is 'threshold.' or 'trend.'")]
    [InlineData("version-missing", "version: The property is required.")]
    [InlineData("version-zero", "version: A rule version is 1 or higher.")]
    [InlineData("title-missing", "title: The property is required.")]
    [InlineData("title-blank", "title: The text is 1 to 200 characters.")]
    [InlineData("title-too-long", "title: The text is 1 to 200 characters.")]
    [InlineData("basis-missing", "basis: The property is required.")]
    [InlineData("basis-too-long", "basis: The text is 1 to 500 characters.")]
    [InlineData("code-missing", "observationCode: The property is required.")]
    [InlineData("code-unknown", "observationCode: The observation code is not one the context records.")]
    [InlineData("bands-missing", "bands: The property is required.")]
    [InlineData("bands-empty", "bands: A threshold rule has 1 to 10 bands.")]
    [InlineData("bands-too-many", "bands: A threshold rule has 1 to 10 bands.")]
    [InlineData("band-null", "bands[1]: A band is an object.")]
    [InlineData("band-severity-missing", "bands[0].severity: The property is required.")]
    [InlineData("band-severity-unknown", "bands[0].severity: 'Severe' is not a severity; use one of Low, Medium, High, Critical.")]
    [InlineData("band-severity-lower-case", "bands[0].severity: 'medium' is not a severity")]
    [InlineData("band-title-missing", "bands[0].title: The property is required.")]
    [InlineData("band-without-limit", "bands[0]: A band has exactly one limit: 'above' or 'below'.")]
    [InlineData("band-with-both-limits", "bands[0]: A band has exactly one limit: 'above' or 'below'.")]
    [InlineData("band-limit-three-decimals", "bands[0].above: A limit has at most 2 decimal places")]
    [InlineData("band-limit-at-plausible-maximum", "bands[0].above: The limit must lie strictly inside the plausible range of Heart rate (20 to 300 /min)")]
    [InlineData("band-limit-below-plausible-minimum", "bands[2].below: The limit must lie strictly inside the plausible range")]
    [InlineData("bands-same-limit", "bands: Two bands are above 100; each limit has one band.")]
    [InlineData("bands-not-more-severe-outwards", "bands: A band further from normal must be more severe: above 130 (Medium) is not more severe than above 100 (Medium).")]
    [InlineData("bands-less-severe-outwards-below", "bands: A band further from normal must be more severe: below 40 (Medium) is not more severe than below 45 (High).")]
    [InlineData("bands-overlap", "bands: Every 'below' limit must be at most every 'above' limit, so that a normal range exists: below 110 overlaps above 100.")]
    [InlineData("criteria-on-a-threshold-rule", "criteria: A threshold rule has bands, not criteria.")]
    [InlineData("unknown-property", "colour")]
    public void Load_BrokenThresholdRule_FailsWithTheFileThePropertyAndTheProblem(string breakage, string expectedError)
    {
        var rule = Threshold("threshold.broken");
        ThresholdBreakages[breakage](rule);

        var exception = Should.Throw<RuleCatalogException>(() => RuleCatalog.Load([new RuleSource("threshold.broken.v1.json", rule.ToJsonString())]));

        exception.Errors.ShouldContain(error => error.StartsWith("threshold.broken.v1.json: ", StringComparison.Ordinal) && error.Contains(expectedError, StringComparison.Ordinal));
        exception.Message.ShouldContain(expectedError);
    }

    [Theory]
    [InlineData("criteria-missing", "criteria: The property is required.")]
    [InlineData("criteria-empty", "criteria: A trend rule has 1 to 10 criteria.")]
    [InlineData("criteria-too-many", "criteria: A trend rule has 1 to 10 criteria.")]
    [InlineData("criterion-null", "criteria[0]: A criterion is an object.")]
    [InlineData("criterion-severity-missing", "criteria[0].severity: The property is required.")]
    [InlineData("criterion-title-blank", "criteria[0].title: The text is 1 to 200 characters.")]
    [InlineData("criterion-window-missing", "criteria[0].windowHours: The property is required.")]
    [InlineData("criterion-window-zero", "criteria[0].windowHours: A window is 1 to 720 hours.")]
    [InlineData("criterion-window-beyond-30-days", "criteria[0].windowHours: A window is 1 to 720 hours.")]
    [InlineData("criterion-rise-missing", "criteria[0].riseAbove: The property is required.")]
    [InlineData("criterion-rise-zero", "criteria[0].riseAbove: A rise is more than 0")]
    [InlineData("criterion-rise-negative", "criteria[0].riseAbove: A rise is more than 0")]
    [InlineData("criterion-rise-three-decimals", "criteria[0].riseAbove: A rise has at most 2 decimal places")]
    [InlineData("criterion-rise-wider-than-the-range", "criteria[0].riseAbove: A rise is more than 0 and less than the width of the type's plausible range")]
    [InlineData("criteria-same-window", "criteria[1].windowHours: Two criteria have a window of 24 hours; each window has one criterion.")]
    [InlineData("bands-on-a-trend-rule", "bands: A trend rule has criteria, not bands.")]
    public void Load_BrokenTrendRule_FailsWithTheFileThePropertyAndTheProblem(string breakage, string expectedError)
    {
        var rule = Trend("trend.broken");
        TrendBreakages[breakage](rule);

        var exception = Should.Throw<RuleCatalogException>(() => RuleCatalog.Load([new RuleSource("trend.broken.v1.json", rule.ToJsonString())]));

        exception.Errors.ShouldContain(error => error == $"trend.broken.v1.json: {expectedError}" || error.StartsWith($"trend.broken.v1.json: {expectedError}", StringComparison.Ordinal));
    }

    [Fact]
    public void Load_ThresholdBreakagesAndTrendBreakages_AreAllTested()
    {
        // Every breakage above has an InlineData row; a new breakage without one would silently go untested.
        ThresholdBreakages.Count.ShouldBe(33);
        TrendBreakages.Count.ShouldBe(16);
    }

    [Fact]
    public void Load_FileNameThatIsNotTheIdAndVersion_Fails()
    {
        var exception = Should.Throw<RuleCatalogException>(() => RuleCatalog.Load([new RuleSource("heart-rate.json", Threshold("threshold.broken").ToJsonString())]));

        exception.Errors.ShouldBe(["heart-rate.json: The file name must be threshold.broken.v1.json, from the rule's id and version."]);
    }

    [Theory]
    [InlineData("{", "broken.json: ")]
    [InlineData("null", "broken.json: The file holds no rule object.")]
    [InlineData("[]", "broken.json: ")]
    public void Load_TextThatIsNotARuleObject_Fails(string json, string expectedStart)
    {
        var exception = Should.Throw<RuleCatalogException>(() => RuleCatalog.Load([new RuleSource("broken.json", json)]));

        exception.Errors.ShouldHaveSingleItem().ShouldStartWith(expectedStart);
    }

    [Fact]
    public void Load_TheSameVersionTwice_Fails()
    {
        var exception = Should.Throw<RuleCatalogException>(() => RuleCatalog.Load([Source(Threshold()), Source(Threshold())]));

        exception.Errors.ShouldBe(["Rule threshold.synthetic v1 is defined 2 times; each version is one file."]);
    }

    [Fact]
    public void Load_TwoThresholdRulesForOneType_Fails()
    {
        var exception = Should.Throw<RuleCatalogException>(() => Load(Threshold("threshold.one"), Threshold("threshold.two")));

        exception.Errors.ShouldHaveSingleItem().ShouldStartWith("The observation type 8867-4 has more than one threshold rule: threshold.one v1, threshold.two v1.");
    }

    [Fact]
    public void Load_AnOlderVersionWithAnotherType_DoesNotClaimTheType()
    {
        // Only the latest versions are evaluated, so only they claim a type.
        var catalog = Load(Threshold("threshold.one", version: 1, code: "8867-4"), Threshold("threshold.one", version: 2, code: "8480-6", Band("High", above: 150)), Threshold("threshold.two"));

        catalog.ThresholdRules.Select(rule => rule.Reference.ToString()).ShouldBe(["threshold.one v2", "threshold.two v1"]);
        catalog.Versions.Select(reference => reference.ToString()).ShouldBe(["threshold.one v1", "threshold.one v2", "threshold.two v1"]);
    }

    [Fact]
    public void Load_SeveralBrokenFiles_ListsEveryProblem()
    {
        var first = Threshold("threshold.first");
        first.Remove("title");
        first.Remove("basis");
        var second = Trend("trend.second");
        second["observationCode"] = "0000-0";

        var exception = Should.Throw<RuleCatalogException>(() => Load(first, second));

        exception.Errors.Count.ShouldBe(3);
        exception.Message.ShouldStartWith("The rule definitions are invalid (3 problem(s)):");
    }

    [Fact]
    public void Load_NoDefinitions_IsAnEmptyCatalog()
    {
        var catalog = RuleCatalog.Load([]);

        catalog.ThresholdRules.ShouldBeEmpty();
        catalog.TrendRules.ShouldBeEmpty();
        catalog.Evaluate([], [], Support.Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void RuleCatalogException_KeepsItsMessageAsTheOnlyError()
    {
        new RuleCatalogException().Errors.ShouldBe(["The rule definitions are invalid."]);
        new RuleCatalogException("broken").Errors.ShouldBe(["broken"]);
        var inner = new InvalidOperationException("cause");
        var wrapped = new RuleCatalogException("broken", inner);
        wrapped.Errors.ShouldBe(["broken"]);
        wrapped.InnerException.ShouldBeSameAs(inner);
    }

    private static JsonArray Bands(JsonObject rule) => rule["bands"]!.AsArray();

    private static JsonObject FirstBand(JsonObject rule) => Bands(rule)[0]!.AsObject();

    private static JsonArray Criteria(JsonObject rule) => rule["criteria"]!.AsArray();

    private static JsonObject FirstCriterion(JsonObject rule) => Criteria(rule)[0]!.AsObject();
}
