using Monitoring.Domain.Alerts;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests.Alerts;

/// <summary>
/// What a hit does to a case's alerts (<see cref="AlertDeduplication.Decide"/>): duplicate, new alert (none current,
/// more severe, window elapsed) or repeat, in that order of precedence.
/// </summary>
public sealed class AlertDeduplicationTests
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(24);

    [Fact]
    public void NoCurrentAlert_RaisesANewOne() =>
        AlertDeduplication.Decide(Hits.HighOxygen(), current: null, alreadyAlerted: false, Window).Value
            .ShouldBe(new RaiseNewAlert(null, RaiseReason.NoCurrentAlert));

    [Fact]
    public void ResolvedCurrentAlert_RaisesANewOneWithoutSuperseding()
    {
        var current = Hits.HighAlert();
        current.Resolve(ResolutionNote.Create("Done.").ShouldSucceed(), "synthetic-persona-cora", Synthetic.Now).ShouldSucceed();

        AlertDeduplication.Decide(Hits.HighOxygen(Synthetic.Now.AddMinutes(5)), current, alreadyAlerted: false, Window).Value
            .ShouldBe(new RaiseNewAlert(null, RaiseReason.NoCurrentAlert));
    }

    [Fact]
    public void SameOrLowerSeverityWithinTheWindow_IsARepeat()
    {
        var current = Hits.CriticalAlert();

        AlertDeduplication.Decide(Hits.CriticalOxygen(Synthetic.Now.AddHours(1)), current, false, Window).Value
            .ShouldBe(new RepeatOfAlert(current));
        AlertDeduplication.Decide(Hits.HighOxygen(Synthetic.Now.AddHours(1)), current, false, Window).Value
            .ShouldBe(new RepeatOfAlert(current));
    }

    [Fact]
    public void AcknowledgedCurrentAlert_StillAbsorbsRepeats()
    {
        var current = Hits.HighAlert();
        current.Acknowledge("synthetic-persona-cora", Synthetic.Now).ShouldSucceed();

        AlertDeduplication.Decide(Hits.HighOxygen(Synthetic.Now.AddHours(1)), current, false, Window).Value
            .ShouldBe(new RepeatOfAlert(current));
    }

    [Fact]
    public void MoreSevereHit_RaisesANewAlertThatSupersedes()
    {
        var current = Hits.HighAlert();

        AlertDeduplication.Decide(Hits.CriticalOxygen(Synthetic.Now.AddMinutes(10)), current, false, Window).Value
            .ShouldBe(new RaiseNewAlert(current, RaiseReason.MoreSevere));
    }

    [Fact]
    public void HitAtTheEndOfTheWindow_IsStillARepeat()
    {
        var current = Hits.HighAlert();

        AlertDeduplication.Decide(Hits.HighOxygen(Synthetic.Now + Window), current, false, Window).Value
            .ShouldBe(new RepeatOfAlert(current));
    }

    [Fact]
    public void HitAfterTheWindow_RaisesANewAlertThatSupersedes()
    {
        var current = Hits.HighAlert();

        AlertDeduplication.Decide(Hits.HighOxygen(Synthetic.Now + Window + TimeSpan.FromSeconds(1)), current, false, Window).Value
            .ShouldBe(new RaiseNewAlert(current, RaiseReason.WindowElapsed));
    }

    [Fact]
    public void ObservationTheCurrentAlertHolds_IsADuplicate()
    {
        var hit = Hits.CriticalOxygen();
        var current = Alert.Raise(hit);

        AlertDeduplication.Decide(hit, current, alreadyAlerted: false, Window).Value.ShouldBeOfType<DuplicateHit>();
    }

    [Fact]
    public void ObservationAnotherAlertHolds_IsADuplicate_EvenWithoutACurrentAlert() =>
        AlertDeduplication.Decide(Hits.CriticalOxygen(), current: null, alreadyAlerted: true, Window).Value.ShouldBeOfType<DuplicateHit>();

    [Fact]
    public void CurrentAlertOfAnotherCaseOrRule_Throws()
    {
        var current = Hits.HighAlert();

        Should.Throw<ArgumentException>(() => AlertDeduplication.Decide(Hits.FastHeartRate(), current, false, Window));
        Should.Throw<ArgumentException>(() => AlertDeduplication.Decide(Hits.HighOxygen(caseId: Guid.CreateVersion7()), current, false, Window));
    }
}
