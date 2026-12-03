using System.Text.Json.Nodes;
using CsCheck;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the threshold rules: for every shipped rule and random plausible
/// values, a value in the normal range is never a hit and any other value is, and a more extreme value is never less
/// severe; and the loader accepts exactly the band sets for which both hold. A failure prints a seed; add it as
/// <c>seed:</c> to replay the case.
/// </summary>
public sealed class ThresholdRuleProperties
{
    private const long Iterations = 2_000;

    private static readonly RuleCatalog Catalog = RuleCatalog.LoadEmbedded();

    private static readonly DateTimeOffset TakenAt = Synthetic.Now.AddHours(-1);

    private static readonly Gen<ThresholdRule> ShippedRules =
        Gen.Int[0, Catalog.ThresholdRules.Count - 1].Select(index => Catalog.ThresholdRules[index]);

    private static readonly string[] SeverityNames = Enum.GetNames<Severity>();

    [Fact]
    public void ShippedRules_AValueIsAHitExactlyWhenOutsideTheNormalRange() =>
        ShippedRules.SelectMany(rule => PlausibleValue(rule.ObservationType).Select(value => (rule, value))).Sample(sample =>
        {
            var (rule, value) = sample;

            var hit = rule.Evaluate(Readings.Of(rule.ObservationType, value, TakenAt), Synthetic.Now);

            if (value >= rule.NormalLow && value <= rule.NormalHigh)
            {
                hit.ShouldBeNull($"{value} {rule.ObservationType.Unit} is in the normal range of {rule.Reference}");
            }
            else
            {
                hit.ShouldNotBeNull().Severity.ShouldBe(rule.Match(value)!.Severity);
            }
        }, iter: Iterations);

    [Fact]
    public void ShippedRules_AMoreExtremeValueIsNeverLessSevere() =>
        ShippedRules.SelectMany(rule => Gen.Select(PlausibleValue(rule.ObservationType), PlausibleValue(rule.ObservationType)).Select(pair => (rule, pair.Item1, pair.Item2)))
            .Sample((rule, first, second) => AssertMonotonic(rule, Math.Min(first, second), Math.Max(first, second)), iter: Iterations);

    /// <summary>
    /// Random band sets on heart rate: the loader accepts a set exactly when, per direction, every band further from
    /// normal is strictly more severe and no two share a limit, and no 'below' limit exceeds an 'above' limit; and every
    /// accepted set keeps the two properties above.
    /// </summary>
    [Fact]
    public void AnyBandSet_IsAcceptedExactlyWhenMonotonicWithANormalRange_AndThenBehaves() =>
        Gen.Select(Bands.Array[1, 4], PlausibleValue(ObservationType.HeartRate), PlausibleValue(ObservationType.HeartRate)).Sample((bands, first, second) =>
        {
            var definition = RuleJson.Threshold(
                "threshold.generated",
                1,
                ObservationType.HeartRate.Code,
                [.. bands.Select(band => band.Above
                    ? RuleJson.Band(SeverityNames[band.Severity], above: band.Limit)
                    : RuleJson.Band(SeverityNames[band.Severity], below: band.Limit))]);

            var accepted = TryLoad(definition, out var rule);

            accepted.ShouldBe(IsMonotonicWithANormalRange(bands), definition.ToJsonString());
            if (rule is not null)
            {
                var (low, high) = (Math.Min(first, second), Math.Max(first, second));
                (rule.Match(low) is null).ShouldBe(low >= rule.NormalLow && low <= rule.NormalHigh);
                AssertMonotonic(rule, low, high);
            }
        }, iter: Iterations);

    /// <summary>Bands on heart rate (plausible 20 to 300): a direction, a severity and a whole limit from 30 to 290.</summary>
    private static Gen<(bool Above, int Severity, int Limit)> Bands { get; } =
        Gen.Select(Gen.Bool, Gen.Int[0, SeverityNames.Length - 1], Gen.Int[3, 29].Select(tens => tens * 10));

    private static Gen<decimal> PlausibleValue(ObservationType type) =>
        Gen.Int[(int)(type.Minimum * 100), (int)(type.Maximum * 100)].Select(hundredths => hundredths / 100m);

    /// <summary>Above the normal range severity never falls as the value rises; below it, never falls as the value drops.</summary>
    private static void AssertMonotonic(ThresholdRule rule, decimal low, decimal high)
    {
        var (lowSeverity, highSeverity) = (SeverityOf(rule, low), SeverityOf(rule, high));
        if (low >= rule.NormalHigh)
        {
            highSeverity.ShouldBeGreaterThanOrEqualTo(lowSeverity, $"{high} is further above normal than {low} in {rule.Reference}");
        }

        if (high <= rule.NormalLow)
        {
            lowSeverity.ShouldBeGreaterThanOrEqualTo(highSeverity, $"{low} is further below normal than {high} in {rule.Reference}");
        }
    }

    /// <summary>The severity of a value, -1 for no hit.</summary>
    private static int SeverityOf(ThresholdRule rule, decimal value) => rule.Match(value) is { } band ? (int)band.Severity : -1;

    private static bool IsMonotonicWithANormalRange((bool Above, int Severity, int Limit)[] bands)
    {
        static bool Outward(IEnumerable<(bool Above, int Severity, int Limit)> side) =>
            side.Zip(side.Skip(1)).All(pair => pair.First.Limit != pair.Second.Limit && pair.Second.Severity > pair.First.Severity);

        var above = bands.Where(band => band.Above).OrderBy(band => band.Limit).ToList();
        var below = bands.Where(band => !band.Above).OrderByDescending(band => band.Limit).ToList();
        var normalRangeExists = above.Count == 0 || below.Count == 0 || below[0].Limit <= above[0].Limit;
        return Outward(above) && Outward(below) && normalRangeExists;
    }

    private static bool TryLoad(JsonObject definition, out ThresholdRule? rule)
    {
        try
        {
            rule = RuleJson.Load(definition).ThresholdRules.Single();
            return true;
        }
        catch (RuleCatalogException)
        {
            rule = null;
            return false;
        }
    }
}
