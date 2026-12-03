using CsCheck;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the weight-gain trend rule on random weight histories of up to
/// ten readings over two weeks:
/// <list type="bullet">
/// <item>evaluating the whole history finds exactly the anchors a brute-force reading of the definition finds;</item>
/// <item>whatever order and batches the readings arrive in, the anchors reported over time are exactly those, each at
/// least once at its final severity (order independence);</item>
/// <item>a new latest reading no heavier than every stored one never produces a hit, and a lighter new reading is never
/// more severe than a heavier one;</item>
/// <item>every hit's evidence is consistent: the rise is the anchor minus the window's lowest reading, above the limit.</item>
/// </list>
/// A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class TrendRuleProperties
{
    private const long Iterations = 1_000;

    private const int MaxReadings = 10;

    private static readonly TrendRule Rule = RuleCatalog.LoadEmbedded().TrendRulesFor(ObservationType.BodyWeight).Single();

    private static readonly DateTimeOffset Start = Synthetic.Now.AddDays(-20);

    /// <summary>A weight from 75.0 to 80.0 kg in tenths, taken at a random minute of two weeks.</summary>
    private static readonly Gen<(int Minute, int Tenths)> WeightReading = Gen.Select(Gen.Int[0, 14 * 24 * 60], Gen.Int[750, 800]);

    private static readonly Gen<(int Minute, int Tenths)[]> History = WeightReading.Array[1, MaxReadings];

    [Fact]
    public void WholeHistory_FindsExactlyTheAnchorsOfTheDefinition() =>
        History.Sample(history =>
        {
            var readings = Record(history);

            var hits = Rule.Evaluate(readings, [], Synthetic.Now);

            Severities(hits).ShouldBe(BruteForce(readings), ignoreOrder: true);
        }, iter: Iterations);

    [Fact]
    public void AnyArrivalOrderAndBatching_ReportsTheSameAnchorsAtTheirFinalSeverity() =>
        Gen.Select(History, Gen.Int.Array[MaxReadings], Gen.Bool.Array[MaxReadings]).Sample((history, order, cuts) =>
        {
            var readings = Record(history);
            var arrival = readings.Select((reading, index) => (reading, key: order[index])).OrderBy(pair => pair.key).Select(pair => pair.reading).ToList();
            var stored = new List<Observation>();
            var reported = new List<RuleHit>();
            var batch = new List<Observation>();

            for (var index = 0; index < arrival.Count; index++)
            {
                batch.Add(arrival[index]);
                if (cuts[index] || index == arrival.Count - 1)
                {
                    reported.AddRange(Rule.Evaluate(batch, stored, Synthetic.Now));
                    stored.AddRange(batch);
                    batch = [];
                }
            }

            var finalSeverities = reported.GroupBy(hit => hit.ObservationId).Select(group => (group.Key, group.Max(hit => hit.Severity)));
            finalSeverities.ShouldBe(BruteForce(readings), ignoreOrder: true);
        }, iter: Iterations);

    [Fact]
    public void ANewLatestReadingNoHeavierThanAnyStoredOne_NeverHits() =>
        Gen.Select(History, Gen.Int[1, 3 * 24 * 60], Gen.Int[0, 50]).Sample((history, minutesLater, tenthsLighter) =>
        {
            var stored = Record(history);
            var latest = Readings.Weight(
                stored.Min(reading => reading.Value) - (tenthsLighter / 10m),
                stored.Max(reading => reading.EffectiveAt).AddMinutes(minutesLater));

            Rule.Evaluate([latest], stored, Synthetic.Now).ShouldBeEmpty();
        }, iter: Iterations);

    [Fact]
    public void ALighterNewLatestReading_IsNeverMoreSevere() =>
        Gen.Select(History, Gen.Int[1, 3 * 24 * 60], Gen.Int[750, 830], Gen.Int[0, 50]).Sample((history, minutesLater, tenths, tenthsLighter) =>
        {
            var stored = Record(history);
            var at = stored.Max(reading => reading.EffectiveAt).AddMinutes(minutesLater);
            var heavier = Readings.Weight(tenths / 10m, at);
            var lighter = Readings.Weight((tenths - tenthsLighter) / 10m, at);

            SeverityOf(Rule.Evaluate([lighter], stored, Synthetic.Now)).ShouldBeLessThanOrEqualTo(SeverityOf(Rule.Evaluate([heavier], stored, Synthetic.Now)));
        }, iter: Iterations);

    [Fact]
    public void EveryHit_HasConsistentEvidence() =>
        Gen.Select(History, History).Sample((storedReadings, newReadings) =>
        {
            var stored = Record(storedReadings);
            var recorded = Record(newReadings);
            var all = stored.Concat(recorded).ToList();

            foreach (var hit in Rule.Evaluate(recorded, stored, Synthetic.Now))
            {
                var criterion = Rule.Criteria.Single(candidate => candidate.Severity == hit.Severity);
                var (baseline, anchor) = (hit.Evidence.Readings[0], hit.Evidence.Readings[1]);
                var window = all.Where(reading => reading.EffectiveAt >= anchor.EffectiveAt - criterion.Window && reading.EffectiveAt <= anchor.EffectiveAt);

                anchor.ObservationId.ShouldBe(hit.ObservationId);
                hit.Evidence.Change.ShouldBe(anchor.Value - baseline.Value);
                hit.Evidence.Change!.Value.ShouldBeGreaterThan(criterion.RiseAbove);
                hit.Evidence.Limit.ShouldBe(criterion.RiseAbove);
                baseline.Value.ShouldBe(window.Min(reading => reading.Value));
                hit.Evidence.Window.ShouldBe(new EvidenceWindow(anchor.EffectiveAt - criterion.Window, anchor.EffectiveAt));
                new[] { baseline.ObservationId, anchor.ObservationId }.ShouldContain(id => recorded.Any(reading => reading.Id == id), "a new reading completes the hit");
            }
        }, iter: Iterations);

    private static List<Observation> Record((int Minute, int Tenths)[] history) =>
        [.. history.Select(reading => Readings.Weight(reading.Tenths / 10m, Start.AddMinutes(reading.Minute)))];

    private static IEnumerable<(Guid Anchor, Severity Severity)> Severities(IEnumerable<RuleHit> hits) =>
        hits.Select(hit => (hit.ObservationId, hit.Severity));

    private static int SeverityOf(IReadOnlyList<RuleHit> hits) => hits.Count == 0 ? -1 : (int)hits.Single().Severity;

    /// <summary>The definition read literally: every reading against every criterion, the most severe one met.</summary>
    private static IEnumerable<(Guid Anchor, Severity Severity)> BruteForce(List<Observation> readings) =>
        readings
            .Select(anchor => (anchor, met: Rule.Criteria
                .Where(criterion => anchor.Value - readings
                    .Where(reading => reading.EffectiveAt >= anchor.EffectiveAt - criterion.Window && reading.EffectiveAt <= anchor.EffectiveAt)
                    .Min(reading => reading.Value) > criterion.RiseAbove)
                .Select(criterion => (Severity?)criterion.Severity)
                .Max()))
            .Where(candidate => candidate.met is not null)
            .Select(candidate => (candidate.anchor.Id, candidate.met!.Value));
}
