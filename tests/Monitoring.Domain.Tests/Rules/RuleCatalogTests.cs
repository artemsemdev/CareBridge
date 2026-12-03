using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;
using static Monitoring.Domain.Tests.Support.Readings;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>The catalog evaluates new readings against every rule: thresholds per reading, trends per case.</summary>
public sealed class RuleCatalogTests
{
    private static readonly RuleCatalog Catalog = RuleCatalog.LoadEmbedded();

    private static readonly DateTimeOffset Start = Synthetic.Now.AddDays(-3);

    [Fact]
    public void Evaluate_AMixedBatch_ReturnsTheThresholdHitsInTimeOrder_ThenTheTrendHits()
    {
        var critical = Of(ObservationType.SystolicBloodPressure, 185m, Start.AddHours(2));
        var lowSaturation = Of(ObservationType.OxygenSaturation, 92m, Start.AddHours(1));
        var normal = Of(ObservationType.HeartRate, 72m, Start);
        var lightest = Weight(80m, Start);
        var heaviest = Weight(82.4m, Start.AddHours(24));

        var hits = Catalog.Evaluate([critical, heaviest, normal, lowSaturation, lightest], [], Synthetic.Now);

        hits.Select(hit => (hit.Rule.Id, hit.Severity, hit.ObservationId)).ShouldBe(
        [
            ("threshold.oxygen-saturation", Severity.High, lowSaturation.Id),
            ("threshold.systolic-blood-pressure", Severity.Critical, critical.Id),
            ("trend.weight-gain", Severity.High, heaviest.Id),
        ]);
    }

    [Fact]
    public void Evaluate_UsesTheHistoryForTrendsOnly()
    {
        var storedHighPressure = Of(ObservationType.SystolicBloodPressure, 190m, Start);
        var storedWeight = Weight(80m, Start);
        var newWeight = Weight(82.5m, Start.AddHours(12));

        var hits = Catalog.Evaluate([newWeight], [storedHighPressure, storedWeight], Synthetic.Now);

        hits.ShouldHaveSingleItem().Rule.Id.ShouldBe("trend.weight-gain", "a stored reading was graded when it arrived");
    }

    [Fact]
    public void Evaluate_NormalReadings_HitNothing()
    {
        var readings = new[]
        {
            Of(ObservationType.HeartRate, 72m, Start),
            Of(ObservationType.SystolicBloodPressure, 128m, Start),
            Of(ObservationType.DiastolicBloodPressure, 82m, Start),
            Of(ObservationType.OxygenSaturation, 97m, Start),
            Of(ObservationType.BloodGlucose, 140m, Start),
            Of(ObservationType.BodyTemperature, 36.8m, Start),
            Weight(80m, Start),
            Weight(80.4m, Start.AddDays(1)),
        };

        Catalog.Evaluate(readings, readings, Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void HistoryNeeded_AsksForTheWeightWindowsOnly()
    {
        var recorded = new[] { Of(ObservationType.HeartRate, 140m, Start), Weight(80m, Start) };

        Catalog.HistoryNeeded(recorded).ShouldBe(
            [new HistoryWindow(Synthetic.CaseId, ObservationType.BodyWeight, Start.AddDays(-7), Start.AddDays(7))]);
    }

    [Fact]
    public void RuleReference_IsAValue()
    {
        var first = Catalog.ThresholdRuleFor(ObservationType.HeartRate)!.Reference;
        var again = RuleCatalog.LoadEmbedded().ThresholdRuleFor(ObservationType.HeartRate)!.Reference;

        again.ShouldBe(first);
        again.GetHashCode().ShouldBe(first.GetHashCode());
        first.ToString().ShouldBe("threshold.heart-rate v1");
    }
}
