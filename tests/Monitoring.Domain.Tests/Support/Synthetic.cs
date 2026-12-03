using CareBridge.BuildingBlocks.Testing.Time;
using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Tests.Support;

/// <summary>Synthetic test data (ADR-010): a fixed instant, a case id and valid readings built through the public API.</summary>
internal static class Synthetic
{
    /// <summary>The current time of the tests: Thursday 2026-01-15 09:30 UTC.</summary>
    public static readonly DateTimeOffset Now = TestClock.DefaultStart;

    /// <summary>A synthetic case id.</summary>
    public static readonly Guid CaseId = new("00000000-0000-4000-8000-000000000101");

    /// <summary>A plausible heart rate of 72 /min.</summary>
    public static Measurement HeartRate72 => Measurement.Create(ObservationType.HeartRate, 72m, "/min").ShouldSucceed();

    /// <summary>A reading taken an hour before <see cref="Now"/>.</summary>
    public static EffectiveTime AnHourAgo => EffectiveTime.Create(Now.AddHours(-1), Now).ShouldSucceed();
}
