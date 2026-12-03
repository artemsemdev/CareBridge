using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>
/// A threshold rule grades one reading: the most severe band that contains the value wins, a limit itself is normal, and
/// the hit names the rule, the band and the reading.
/// </summary>
public sealed class ThresholdRuleTests
{
    private static readonly RuleCatalog Catalog = RuleCatalog.LoadEmbedded();

    private static readonly DateTimeOffset TakenAt = Synthetic.Now.AddMinutes(-30);

    /// <summary>Each limit of every shipped band: the limit is normal (or in the band inside it), a hundredth beyond is not.</summary>
    [Theory]
    [InlineData("8480-6", 140, null, 140.01, "Medium")]
    [InlineData("8480-6", 160, "Medium", 160.01, "High")]
    [InlineData("8480-6", 180, "High", 180.01, "Critical")]
    [InlineData("8462-4", 90, null, 90.01, "Medium")]
    [InlineData("8462-4", 100, "Medium", 100.01, "High")]
    [InlineData("8462-4", 120, "High", 120.01, "Critical")]
    [InlineData("8867-4", 120, null, 120.01, "High")]
    [InlineData("8867-4", 50, null, 49.99, "High")]
    [InlineData("59408-5", 94, null, 93.99, "High")]
    [InlineData("59408-5", 90, "High", 89.99, "Critical")]
    [InlineData("2339-0", 300, null, 300.01, "High")]
    [InlineData("2339-0", 70, null, 69.99, "High")]
    [InlineData("8310-5", 38.5, null, 38.51, "Medium")]
    public void Evaluate_AtAndJustBeyondEachLimit(string code, double atLimit, string? severityAtLimit, double beyond, string severityBeyond)
    {
        var type = ObservationType.FromCode(code).ShouldSucceed();
        var rule = Catalog.ThresholdRuleFor(type).ShouldNotBeNull();

        var atLimitHit = rule.Evaluate(Readings.Of(type, Hundredths(atLimit), TakenAt), Synthetic.Now);

        (atLimitHit?.Severity.ToString()).ShouldBe(severityAtLimit);
        rule.Evaluate(Readings.Of(type, Hundredths(beyond), TakenAt), Synthetic.Now).ShouldNotBeNull().Severity.ToString().ShouldBe(severityBeyond);
    }

    /// <summary>A test value from <see cref="InlineDataAttribute"/>, rounded to hundredths as typed.</summary>
    internal static decimal Hundredths(double value) => decimal.Round((decimal)value, 2);

    [Fact]
    public void Evaluate_AHit_NamesTheRuleTheBandAndTheReading()
    {
        var rule = Catalog.ThresholdRuleFor(ObservationType.SystolicBloodPressure).ShouldNotBeNull();
        var reading = Readings.Of(ObservationType.SystolicBloodPressure, 195m, TakenAt);

        var hit = rule.Evaluate(reading, Synthetic.Now).ShouldNotBeNull();

        hit.Rule.ShouldBe(rule.Reference);
        hit.Rule.Id.ShouldBe("threshold.systolic-blood-pressure");
        hit.Rule.Version.ShouldBe(1);
        hit.Rule.Kind.ShouldBe(RuleKind.Threshold);
        hit.Severity.ShouldBe(Severity.Critical);
        hit.ObservationType.ShouldBe(ObservationType.SystolicBloodPressure);
        hit.CaseId.ShouldBe(Synthetic.CaseId);
        hit.ObservationId.ShouldBe(reading.Id);
        hit.Title.ShouldBe("Critical systolic blood pressure");
        hit.Description.ShouldBe("Systolic blood pressure of 195 mm[Hg] is above 180 mm[Hg].");
        hit.EvaluatedAt.ShouldBe(Synthetic.Now);
        hit.Evidence.Readings.ShouldBe([new EvidenceReading(reading.Id, 195m, "mm[Hg]", TakenAt)]);
        hit.Evidence.Limit.ShouldBe(180m);
        hit.Evidence.Change.ShouldBeNull();
        hit.Evidence.Window.ShouldBeNull();
        hit.ToString().ShouldBe($"threshold.systolic-blood-pressure v1 Critical on observation {reading.Id} of case {Synthetic.CaseId}");
    }

    [Fact]
    public void Evaluate_ALowReading_SaysBelow()
    {
        var rule = Catalog.ThresholdRuleFor(ObservationType.OxygenSaturation).ShouldNotBeNull();

        var hit = rule.Evaluate(Readings.Of(ObservationType.OxygenSaturation, 85m, TakenAt), Synthetic.Now).ShouldNotBeNull();

        hit.Description.ShouldBe("Oxygen saturation in Arterial blood by Pulse oximetry of 85 % is below 90 %.");
        hit.Title.ShouldBe("Critical oxygen saturation");
    }

    [Fact]
    public void Evaluate_ValueWithDecimals_IsWrittenWithoutTrailingZeros()
    {
        var rule = Catalog.ThresholdRuleFor(ObservationType.BodyTemperature).ShouldNotBeNull();

        var hit = rule.Evaluate(Readings.Of(ObservationType.BodyTemperature, 38.60m, TakenAt), Synthetic.Now).ShouldNotBeNull();

        hit.Description.ShouldBe("Body temperature of 38.6 Cel is above 38.5 Cel.");
    }

    [Fact]
    public void Evaluate_AReadingOfAnotherType_Throws()
    {
        var rule = Catalog.ThresholdRuleFor(ObservationType.HeartRate).ShouldNotBeNull();

        Should.Throw<ArgumentException>(() => rule.Evaluate(Readings.Of(ObservationType.BodyTemperature, 37m, TakenAt), Synthetic.Now))
            .Message.ShouldContain("threshold.heart-rate v1 evaluates 8867-4, not 8310-5.");
    }

    [Fact]
    public void Match_PicksTheMostSevereBand_WhicheverOrderTheFileListsThem()
    {
        // The file lists the bands from the least to the most severe; the rule orders them itself.
        var rule = RuleJson.Load(RuleJson.Threshold(
                "threshold.synthetic",
                1,
                "8480-6",
                RuleJson.Band("Critical", above: 180),
                RuleJson.Band("Medium", above: 140),
                RuleJson.Band("High", above: 160)))
            .ThresholdRules.Single();

        rule.Match(200m)!.Severity.ShouldBe(Severity.Critical);
        rule.Match(170m)!.Severity.ShouldBe(Severity.High);
        rule.Match(150m)!.Severity.ShouldBe(Severity.Medium);
        rule.Match(140m).ShouldBeNull();
        rule.NormalLow.ShouldBe(ObservationType.SystolicBloodPressure.Minimum);
        rule.NormalHigh.ShouldBe(140m);
    }

    [Fact]
    public void Band_ContainsOnlyValuesStrictlyBeyondItsLimit()
    {
        var rule = Catalog.ThresholdRuleFor(ObservationType.HeartRate).ShouldNotBeNull();
        var high = rule.Bands.Single(band => band.Direction == ThresholdDirection.Above);
        var low = rule.Bands.Single(band => band.Direction == ThresholdDirection.Below);

        high.Contains(120m).ShouldBeFalse();
        high.Contains(120.01m).ShouldBeTrue();
        low.Contains(50m).ShouldBeFalse();
        low.Contains(49.99m).ShouldBeTrue();
        (high.Limit, low.Limit).ShouldBe((120m, 50m));
    }
}
