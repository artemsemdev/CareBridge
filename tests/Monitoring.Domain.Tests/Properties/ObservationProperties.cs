using CsCheck;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Tests.Support;
using static Monitoring.Domain.Tests.Support.Synthetic;

namespace Monitoring.Domain.Tests.Properties;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) of the effective-time window and of recording: an effective time is
/// accepted exactly inside its window and kept as the same instant in UTC to the microsecond, and every recorded
/// observation raises one event that describes it. A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class ObservationProperties
{
    private const long Iterations = 2_000;

    private static readonly Gen<ObservationType> Types = Gen.Int[0, ObservationType.All.Count - 1].Select(index => ObservationType.All[index]);

    /// <summary>Instants from 400 days before <see cref="Synthetic.Now"/> to a day after it, with sub-microsecond ticks.</summary>
    private static readonly Gen<DateTimeOffset> Instants = Gen.Select(
        Gen.Long[TimeSpan.FromDays(-400).Ticks, TimeSpan.FromDays(1).Ticks],
        Gen.Int[-14 * 60, 14 * 60],
        (ticks, offsetMinutes) => Now.AddTicks(ticks).ToOffset(TimeSpan.FromMinutes(offsetMinutes)));

    [Fact]
    public void EffectiveTime_IsAcceptedExactlyInsideItsWindow_AsTheSameInstantInUtcToTheMicrosecond() =>
        Instants.Sample(instant =>
        {
            var expected = instant <= Now + EffectiveTime.ClockSkew && instant >= Now.AddDays(-EffectiveTime.MaxAgeInDays);

            var result = EffectiveTime.Create(instant, Now);

            if (expected)
            {
                var effective = result.ShouldSucceed().Value;
                effective.Offset.ShouldBe(TimeSpan.Zero);
                (effective.Ticks % 10).ShouldBe(0L, "whole microseconds");
                (instant - effective).ShouldBeInRange(TimeSpan.Zero, TimeSpan.FromTicks(9));
            }
            else
            {
                result.ShouldFailOn("effectiveAt");
            }
        }, iter: Iterations);

    [Fact]
    public void EveryRecordedObservation_RaisesOneEventThatDescribesIt() =>
        Gen.Select(Types, Gen.Guid, Gen.Int[0, 60 * 24 * 365], Gen.Enum<ObservationSource>())
            .Sample((type, caseId, minutesAgo, source) =>
            {
                if (caseId == Guid.Empty)
                {
                    return;
                }

                var measurement = Measurement.Create(type, type.Minimum, type.Unit).ShouldSucceed();
                var effective = EffectiveTime.Create(Now.AddMinutes(-minutesAgo), Now).ShouldSucceed();

                var observation = Observation.Record(caseId, measurement, effective, source, Now).ShouldSucceed();

                observation.DequeueDomainEvents().ShouldBe([new ObservationRecorded(observation.Id, caseId, type.Code, effective.Value, Now)]);
                (observation.Type, observation.Value, observation.Unit, observation.Source).ShouldBe((type, type.Minimum, type.Unit, source));
            }, iter: Iterations);
}
