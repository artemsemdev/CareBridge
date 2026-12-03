using Monitoring.Domain.Alerts;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;

namespace Monitoring.Domain.Tests.Support;

/// <summary>
/// Synthetic rule hits for the alert tests (ADR-010), produced by the shipped rules themselves: the oxygen saturation rule
/// grades below 94 % High and below 90 % Critical; the heart-rate rule grades above 120 /min High.
/// </summary>
internal static class Hits
{
    private static readonly RuleCatalog Catalog = RuleCatalog.LoadEmbedded();

    /// <summary>Gets the oxygen saturation rule.</summary>
    public static ThresholdRule OxygenRule { get; } = Catalog.ThresholdRuleFor(ObservationType.OxygenSaturation)!;

    /// <summary>Gets the heart-rate rule.</summary>
    public static ThresholdRule HeartRateRule { get; } = Catalog.ThresholdRuleFor(ObservationType.HeartRate)!;

    /// <summary>A hit of the oxygen saturation rule: a reading of <paramref name="percent"/> taken a minute before <paramref name="evaluatedAt"/>.</summary>
    public static RuleHit Oxygen(decimal percent, DateTimeOffset? evaluatedAt = null, Guid? caseId = null)
    {
        var now = evaluatedAt ?? Synthetic.Now;
        var reading = Readings.Of(ObservationType.OxygenSaturation, percent, now.AddMinutes(-2), caseId);
        return OxygenRule.Evaluate(reading, now) ?? throw new InvalidOperationException($"{percent} % is not a hit.");
    }

    /// <summary>A High hit of the oxygen saturation rule (92 %).</summary>
    public static RuleHit HighOxygen(DateTimeOffset? evaluatedAt = null, Guid? caseId = null) => Oxygen(92m, evaluatedAt, caseId);

    /// <summary>A Critical hit of the oxygen saturation rule (86 %).</summary>
    public static RuleHit CriticalOxygen(DateTimeOffset? evaluatedAt = null, Guid? caseId = null) => Oxygen(86m, evaluatedAt, caseId);

    /// <summary>A High hit of the heart-rate rule (130 /min).</summary>
    public static RuleHit FastHeartRate(DateTimeOffset? evaluatedAt = null, Guid? caseId = null)
    {
        var now = evaluatedAt ?? Synthetic.Now;
        var reading = Readings.Of(ObservationType.HeartRate, 130m, now.AddMinutes(-2), caseId);
        return HeartRateRule.Evaluate(reading, now)!;
    }

    /// <summary>The weight-gain hits of the heart-failure demo week.</summary>
    public static IReadOnlyList<RuleHit> WeightTrend(Guid? caseId = null)
    {
        var week = HeartFailureWeek.Record(caseId);
        return Catalog.Evaluate(week, [], Synthetic.Now).Where(hit => hit.Rule.Kind == RuleKind.Trend).ToList();
    }

    /// <summary>A Critical alert raised from an oxygen hit, with its domain events cleared.</summary>
    public static Alert CriticalAlert(DateTimeOffset? raisedAt = null)
    {
        var alert = Alert.Raise(CriticalOxygen(raisedAt));
        alert.DequeueDomainEvents();
        return alert;
    }

    /// <summary>A High alert raised from an oxygen hit, with its domain events cleared.</summary>
    public static Alert HighAlert(DateTimeOffset? raisedAt = null)
    {
        var alert = Alert.Raise(HighOxygen(raisedAt));
        alert.DequeueDomainEvents();
        return alert;
    }
}
