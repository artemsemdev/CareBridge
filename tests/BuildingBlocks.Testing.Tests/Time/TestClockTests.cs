using CareBridge.BuildingBlocks.Testing.Time;

namespace BuildingBlocks.Testing.Tests.Time;

public sealed class TestClockTests
{
    [Fact]
    public void Create_Default_StartsAtFixedInstantInUtc()
    {
        var clock = TestClock.Create();

        clock.ShouldSatisfyAllConditions(
            () => clock.GetUtcNow().ShouldBe(new DateTimeOffset(2026, 1, 15, 9, 30, 0, TimeSpan.Zero)),
            () => clock.LocalTimeZone.ShouldBe(TimeZoneInfo.Utc));
    }

    [Fact]
    public void AdvanceHours_FortyEightHours_MovesClockForward()
    {
        var clock = TestClock.Create();

        var now = clock.AdvanceHours(48);

        now.ShouldBe(TestClock.DefaultStart.AddHours(48));
    }

    [Fact]
    public void AdvanceMinutesAndDays_Combined_AddUp()
    {
        var clock = TestClock.Create();
        clock.AdvanceDays(2);

        var now = clock.AdvanceMinutes(90);

        now.ShouldBe(TestClock.DefaultStart.AddDays(2).AddMinutes(90));
    }

    [Fact]
    public void AdvanceTo_FutureInstant_SetsTheClock()
    {
        var clock = TestClock.Create();
        var target = TestClock.DefaultStart.AddDays(3);

        var now = clock.AdvanceTo(target);

        now.ShouldBe(target);
    }

    [Fact]
    public void AdvanceTo_PastInstant_Throws()
    {
        var clock = TestClock.Create();

        Should.Throw<ArgumentOutOfRangeException>(() => clock.AdvanceTo(TestClock.DefaultStart.AddSeconds(-1)));
    }

    [Fact]
    public void AdvanceHours_Negative_Throws()
    {
        var clock = TestClock.Create();

        Should.Throw<ArgumentOutOfRangeException>(() => clock.AdvanceHours(-1));
    }

    [Fact]
    public void AdvanceHours_PastTimerDueTime_FiresTimer()
    {
        var clock = TestClock.Create();
        var fired = 0;
        using var timer = clock.CreateTimer(_ => fired++, null, TimeSpan.FromHours(48), Timeout.InfiniteTimeSpan);
        clock.AdvanceHours(47);

        clock.AdvanceHours(1);

        fired.ShouldBe(1);
    }

    [Fact]
    public async Task AdvanceMinutes_PendingDelay_CompletesWithoutWaiting()
    {
        var clock = TestClock.Create();
        var delay = Task.Delay(TimeSpan.FromMinutes(30), clock, TestContext.Current.CancellationToken);

        clock.AdvanceMinutes(30);

        await delay.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        delay.IsCompletedSuccessfully.ShouldBeTrue();
    }
}
