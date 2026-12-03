using Monitoring.Domain.Observations;
using Monitoring.Domain.Tests.Support;
using static Monitoring.Domain.Tests.Support.Synthetic;

namespace Monitoring.Domain.Tests.Observations;

/// <summary>The effective time: from a year ago to five minutes ahead of now, kept in UTC to the microsecond.</summary>
public sealed class EffectiveTimeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-60 * 24 * 30)]
    [InlineData(5)] // a device clock running five minutes fast
    public void Create_WithinTheWindow_ReturnsTheInstant(int minutesFromNow)
    {
        var instant = Now.AddMinutes(minutesFromNow);

        EffectiveTime.Create(instant, Now).ShouldSucceed().Value.ShouldBe(instant);
    }

    [Fact]
    public void Create_ExactlyAYearAgo_IsAccepted_AndATickOlderIsNot()
    {
        EffectiveTime.Create(Now.AddDays(-EffectiveTime.MaxAgeInDays), Now).ShouldSucceed();
        EffectiveTime.Create(Now.AddDays(-EffectiveTime.MaxAgeInDays).AddTicks(-1), Now).ShouldFailOn("effectiveAt")
            .Problem.ShouldBe("The effective time cannot be more than 365 days ago.");
    }

    [Fact]
    public void Create_MoreThanTheClockSkewAhead_ReturnsValidationFailedOnEffectiveAt() =>
        EffectiveTime.Create(Now + EffectiveTime.ClockSkew + TimeSpan.FromTicks(1), Now).ShouldFailOn("effectiveAt")
            .Problem.ShouldBe("The effective time cannot be in the future (a device clock may be at most 5 minutes ahead).");

    [Fact]
    public void Create_ADeviceClockResetTo1970_IsRefused() =>
        EffectiveTime.Create(DateTimeOffset.UnixEpoch, Now).ShouldFailOn("effectiveAt");

    [Fact]
    public void Create_KeepsTheInstantInUtc()
    {
        var local = new DateTimeOffset(2026, 1, 15, 4, 0, 0, TimeSpan.FromHours(-5)); // 09:00 UTC

        var effective = EffectiveTime.Create(local, Now).ShouldSucceed();

        effective.Value.Offset.ShouldBe(TimeSpan.Zero);
        effective.Value.ShouldBe(local);
        effective.ToString().ShouldBe("2026-01-15T09:00:00.0000000+00:00");
    }

    [Fact]
    public void Create_TruncatesToTheWholeMicrosecond_ThePrecisionOfTheStore()
    {
        var withTicks = Now.AddMinutes(-1).AddTicks(1_234_567);

        EffectiveTime.Create(withTicks, Now).ShouldSucceed().Value.ShouldBe(Now.AddMinutes(-1).AddTicks(1_234_560));
    }
}
