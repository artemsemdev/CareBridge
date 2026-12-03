using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Tests.Support;

/// <summary>Synthetic readings for the rule tests (ADR-010), recorded through the domain's own factories.</summary>
internal static class Readings
{
    /// <summary>Records a reading of <paramref name="type"/>, taken at <paramref name="effectiveAt"/> and recorded a minute later.</summary>
    public static Observation Of(ObservationType type, decimal value, DateTimeOffset effectiveAt, Guid? caseId = null)
    {
        var now = effectiveAt.AddMinutes(1);
        return Observation.Record(
                caseId ?? Synthetic.CaseId,
                Measurement.Create(type, value, type.Unit).ShouldSucceed(),
                EffectiveTime.Create(effectiveAt, now).ShouldSucceed(),
                ObservationSource.Device,
                now)
            .ShouldSucceed();
    }

    /// <summary>Records a body weight in kg.</summary>
    public static Observation Weight(decimal kilograms, DateTimeOffset effectiveAt, Guid? caseId = null) =>
        Of(ObservationType.BodyWeight, kilograms, effectiveAt, caseId);
}

/// <summary>
/// The heart-failure demo patient's week of morning weights, as Monitoring.Migrator's <c>DemoObservationSeeder</c> seeds
/// it: 82.4 kg, 0.2 kg more on odd days, and 1.1 kg more each day over the last three days, at 07:05 UTC. The rise of
/// the last three days, 3.3 kg, is the fluid-retention pattern the weight-gain rule must find: 2.2 kg within 48 hours.
/// </summary>
internal static class HeartFailureWeek
{
    /// <summary>The last day of the week: the day before <see cref="Synthetic.Now"/>.</summary>
    public static readonly DateOnly LastDay = DateOnly.FromDateTime(Synthetic.Now.UtcDateTime).AddDays(-1);

    /// <summary>Gets the seven weights in kg, oldest first, with the day they were taken.</summary>
    public static IReadOnlyList<(DateTimeOffset At, decimal Kilograms)> Weights { get; } =
    [
        .. Enumerable.Range(0, 7).Select(day =>
        {
            var date = LastDay.AddDays(day - 6);
            var gain = Math.Max(0, day - 3) * 1.1m;
            return (new DateTimeOffset(date.ToDateTime(new TimeOnly(7, 5)), TimeSpan.Zero), 82.4m + (day % 2 * 0.2m) + gain);
        }),
    ];

    /// <summary>Records the week for a case.</summary>
    public static IReadOnlyList<Observation> Record(Guid? caseId = null) =>
        [.. Weights.Select(weight => Readings.Weight(weight.Kilograms, weight.At, caseId))];
}
