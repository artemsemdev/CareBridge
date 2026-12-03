using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;
using static Monitoring.Domain.Tests.Support.Readings;

namespace Monitoring.Domain.Tests.Rules;

/// <summary>
/// The weight-gain trend rule (<c>trend.weight-gain</c>): a rise of more than 2 kg within 48 hours (High) or more than
/// 2.5 kg within 7 days (Medium), measured as the anchor reading minus the lowest reading of the window that ends at the
/// anchor, both ends included; readings that arrive late or in a batch.
/// </summary>
public sealed class TrendRuleTests
{
    private static readonly TrendRule Rule = RuleCatalog.LoadEmbedded().TrendRulesFor(ObservationType.BodyWeight).Single();

    private static readonly DateTimeOffset Start = Synthetic.Now.AddDays(-20);

    /// <summary>Acceptance criterion of #70: the trend rule fires on the synthetic heart-failure week the migrator seeds.</summary>
    [Fact]
    public void HeartFailureWeek_AsOneBatch_FiresTheRuleOnTheLastTwoDays()
    {
        var week = HeartFailureWeek.Record();

        var hits = Rule.Evaluate(week, [], Synthetic.Now);

        hits.Select(hit => (hit.ObservationId, hit.Severity, hit.Evidence.Change)).ShouldBe(
        [
            (week[5].Id, Severity.High, 2.2m),
            (week[6].Id, Severity.High, 2.2m),
        ]);
        var last = hits[^1];
        last.Rule.ToString().ShouldBe("trend.weight-gain v1");
        last.Rule.Kind.ShouldBe(RuleKind.Trend);
        last.CaseId.ShouldBe(Synthetic.CaseId);
        last.ObservationType.ShouldBe(ObservationType.BodyWeight);
        last.Title.ShouldBe("Weight gain of more than 2 kg in 48 hours");
        last.Evidence.Readings.Select(reading => (reading.ObservationId, reading.Value, reading.Unit)).ShouldBe([(week[4].Id, 83.5m, "kg"), (week[6].Id, 85.7m, "kg")]);
        last.Evidence.Limit.ShouldBe(2m);
        last.Evidence.Window.ShouldBe(new EvidenceWindow(week[6].EffectiveAt.AddHours(-48), week[6].EffectiveAt));
        last.Evidence.Window!.Duration.ShouldBe(TimeSpan.FromHours(48));
        last.EvaluatedAt.ShouldBe(Synthetic.Now);
    }

    [Fact]
    public void HeartFailureWeek_OneReadingADay_FiresWhenTheFifthAndSixthDayArrive()
    {
        var week = HeartFailureWeek.Record();
        var stored = new List<Observation>();
        var firedOn = new List<int>();

        for (var day = 0; day < week.Count; day++)
        {
            if (Rule.Evaluate([week[day]], stored, Synthetic.Now).Count > 0)
            {
                firedOn.Add(day);
            }

            stored.Add(week[day]);
        }

        firedOn.ShouldBe([5, 6]);
    }

    [Fact]
    public void HeartFailureWeek_ArrivingNewestFirst_FiresTheSameHits()
    {
        var week = HeartFailureWeek.Record();
        var stored = new List<Observation>();
        var hits = new List<RuleHit>();

        foreach (var reading in week.Reverse())
        {
            hits.AddRange(Rule.Evaluate([reading], stored, Synthetic.Now));
            stored.Add(reading);
        }

        hits.Select(hit => hit.ObservationId).Distinct().Order().ShouldBe(new[] { week[5].Id, week[6].Id }.Order());
        hits.ShouldAllBe(hit => hit.Severity == Severity.High);
    }

    [Theory]
    [InlineData(2.00, null)]
    [InlineData(2.01, Severity.High)]
    [InlineData(2.50, Severity.High)]
    public void Rise_Within48Hours_MustBeMoreThan2Kg(double rise, Severity? expected)
    {
        var baseline = Weight(80m, Start);
        var anchor = Weight(80m + ThresholdRuleTests.Hundredths(rise), Start.AddHours(47));

        var hits = Rule.Evaluate([anchor], [baseline], Synthetic.Now);

        (hits.SingleOrDefault()?.Severity).ShouldBe(expected);
    }

    [Theory]
    [InlineData(2.50, null)]
    [InlineData(2.51, Severity.Medium)]
    public void Rise_Within7Days_MustBeMoreThan2Point5Kg(double rise, Severity? expected)
    {
        var baseline = Weight(80m, Start);
        var anchor = Weight(80m + ThresholdRuleTests.Hundredths(rise), Start.AddDays(5));

        var hits = Rule.Evaluate([anchor], [baseline], Synthetic.Now);

        (hits.SingleOrDefault()?.Severity).ShouldBe(expected);
    }

    [Fact]
    public void Window_IncludesAReadingExactly48HoursBefore_AndNotOneAMicrosecondEarlier()
    {
        var anchorAt = Start.AddDays(3);
        var atTheEdge = Weight(80m, anchorAt.AddHours(-48));
        var justOutside = Weight(80m, anchorAt.AddHours(-48).AddTicks(-10));

        Rule.Evaluate([Weight(82.01m, anchorAt)], [atTheEdge], Synthetic.Now).ShouldHaveSingleItem().Severity.ShouldBe(Severity.High);
        Rule.Evaluate([Weight(82.01m, anchorAt)], [justOutside], Synthetic.Now).ShouldBeEmpty("2.01 kg in 7 days is not more than 2.5 kg");
    }

    [Fact]
    public void Window_IncludesAReadingExactly7DaysBefore_AndNotOneAMicrosecondEarlier()
    {
        var anchorAt = Start.AddDays(10);

        Rule.Evaluate([Weight(83m, anchorAt)], [Weight(80m, anchorAt.AddDays(-7))], Synthetic.Now).ShouldHaveSingleItem().Severity.ShouldBe(Severity.Medium);
        Rule.Evaluate([Weight(83m, anchorAt)], [Weight(80m, anchorAt.AddDays(-7).AddTicks(-10))], Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void BothCriteriaMet_TheMoreSevereWins()
    {
        var hits = Rule.Evaluate([Weight(83m, Start.AddHours(24))], [Weight(80m, Start)], Synthetic.Now);

        var hit = hits.ShouldHaveSingleItem();
        hit.Severity.ShouldBe(Severity.High);
        hit.Evidence.Window!.Duration.ShouldBe(TimeSpan.FromHours(48));
        hit.Description.ShouldBe(
            "Body weight rose by 3 kg within 48 hours, more than 2 kg: from 80 kg on 2025-12-26 09:30 UTC to 83 kg on 2025-12-27 09:30 UTC.");
    }

    [Fact]
    public void SevenDayCriterion_DescribesItsWindowInDays()
    {
        var hit = Rule.Evaluate([Weight(82.76m, Start.AddDays(6))], [Weight(80.25m, Start)], Synthetic.Now).ShouldHaveSingleItem();

        hit.Severity.ShouldBe(Severity.Medium);
        hit.Title.ShouldBe("Weight gain of more than 2.5 kg in 7 days");
        hit.Description.ShouldStartWith("Body weight rose by 2.51 kg within 7 days, more than 2.5 kg");
        hit.Evidence.Change.ShouldBe(2.51m);
        hit.Evidence.Limit.ShouldBe(2.5m);
    }

    [Fact]
    public void Baseline_IsTheLowestReadingOfTheWindow_NotTheFirst()
    {
        var anchorAt = Start.AddHours(40);
        var history = new[] { Weight(81m, Start), Weight(79.5m, Start.AddHours(12)), Weight(80.5m, Start.AddHours(24)) };

        var hit = Rule.Evaluate([Weight(81.6m, anchorAt)], history, Synthetic.Now).ShouldHaveSingleItem();

        hit.Evidence.Readings[0].ObservationId.ShouldBe(history[1].Id);
        hit.Evidence.Change.ShouldBe(2.1m);
    }

    [Fact]
    public void Baseline_OfEqualLowestValues_IsTheEarliest()
    {
        var earlier = Weight(80m, Start);
        var later = Weight(80m, Start.AddHours(12));

        var hit = Rule.Evaluate([Weight(82.5m, Start.AddHours(24))], [later, earlier], Synthetic.Now).ShouldHaveSingleItem();

        hit.Evidence.Readings[0].ObservationId.ShouldBe(earlier.Id);
    }

    [Fact]
    public void AWeightLoss_IsNoHit()
    {
        Rule.Evaluate([Weight(77m, Start.AddHours(24))], [Weight(80m, Start)], Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void ALateLighterReading_CompletesAHitOnTheStoredLaterReading()
    {
        // The anchor arrived first; nothing was in its window yet.
        var anchor = Weight(82.5m, Start.AddHours(30));
        Rule.Evaluate([anchor], [], Synthetic.Now).ShouldBeEmpty();

        // The morning weight of the day before arrives late, from a scale that was offline.
        var late = Weight(80m, Start);
        var hit = Rule.Evaluate([late], [anchor], Synthetic.Now).ShouldHaveSingleItem();

        hit.ObservationId.ShouldBe(anchor.Id, "the hit is about the anchor, the later and heavier reading");
        hit.Evidence.Readings.Select(reading => reading.ObservationId).ShouldBe([late.Id, anchor.Id]);
        hit.Severity.ShouldBe(Severity.High);
    }

    [Fact]
    public void ALateReadingThatIsNotTheBaseline_ReportsNothingAgain()
    {
        var baseline = Weight(80m, Start);
        var anchor = Weight(82.5m, Start.AddHours(30));
        Rule.Evaluate([baseline, anchor], [], Synthetic.Now).ShouldHaveSingleItem();

        // A reading between them, heavier than the baseline, changes neither the anchor's rise nor its baseline.
        var between = Weight(81m, Start.AddHours(15));

        Rule.Evaluate([between], [baseline, anchor], Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void AReadingMoreThan7DaysBeforeEveryStoredReading_ReEvaluatesNothing()
    {
        var anchor = Weight(85m, Start.AddDays(10));

        Rule.Evaluate([Weight(80m, Start)], [anchor], Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void AReadingAfterTheAnchor_IsNotInItsWindow()
    {
        var hits = Rule.Evaluate([Weight(80m, Start.AddHours(10))], [Weight(83m, Start)], Synthetic.Now);

        hits.ShouldBeEmpty("a lighter reading after a heavier one is a loss, whatever the order they arrive in");
    }

    [Fact]
    public void OtherCasesAndOtherTypes_AreIgnored()
    {
        var otherCase = Guid.CreateVersion7();
        var history = new[]
        {
            Weight(78m, Start, otherCase),
            Of(ObservationType.HeartRate, 60m, Start),
        };
        var recorded = new[]
        {
            Weight(81m, Start.AddHours(24)),
            Of(ObservationType.HeartRate, 140m, Start.AddHours(24)),
        };

        Rule.Evaluate(recorded, history, Synthetic.Now).ShouldBeEmpty();
    }

    [Fact]
    public void SeveralCasesInOneBatch_AreEvaluatedEachOnItsOwn()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var recorded = new[]
        {
            Weight(80m, Start, first),
            Weight(82.5m, Start.AddHours(24), first),
            Weight(90m, Start, second),
            Weight(90.5m, Start.AddHours(24), second),
        };

        Rule.Evaluate(recorded, [], Synthetic.Now).ShouldHaveSingleItem().CaseId.ShouldBe(first);
    }

    [Fact]
    public void HistoryNeeded_IsTheLongestWindowAroundTheNewReadingsOfEachCase()
    {
        var other = Guid.CreateVersion7();
        var recorded = new[]
        {
            Weight(80m, Start),
            Weight(81m, Start.AddDays(2)),
            Weight(70m, Start.AddDays(1), other),
            Of(ObservationType.HeartRate, 70m, Start),
        };

        var windows = Rule.HistoryNeeded(recorded);

        windows.ShouldBe(
        [
            new HistoryWindow(Synthetic.CaseId, ObservationType.BodyWeight, Start.AddDays(-7), Start.AddDays(9)),
            new HistoryWindow(other, ObservationType.BodyWeight, Start.AddDays(-6), Start.AddDays(8)),
        ]);
        Rule.HistoryNeeded([Of(ObservationType.HeartRate, 70m, Start)]).ShouldBeEmpty();
    }
}
