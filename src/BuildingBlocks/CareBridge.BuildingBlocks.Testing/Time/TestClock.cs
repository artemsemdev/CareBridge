using Microsoft.Extensions.Time.Testing;

namespace CareBridge.BuildingBlocks.Testing.Time;

/// <summary>
/// Creates <see cref="FakeTimeProvider"/> clocks for tests. Production code gets time only from
/// <see cref="TimeProvider"/>; tests start from a fixed instant and advance the clock explicitly
/// (test strategy §5.4). Never read the wall clock in a test.
/// </summary>
/// <example>
/// <code>
/// var clock = TestClock.Create();
/// var task = CareTask.Create("Call patient", dueIn: TimeSpan.FromHours(48), clock);
/// clock.AdvanceHours(49);
/// task.IsOverdue(clock).ShouldBeTrue();
/// </code>
/// </example>
public static class TestClock
{
    /// <summary>
    /// The default start instant: Thursday 2026-01-15 09:30 UTC, a weekday morning, so that business-hour rules
    /// behave as they would during a normal shift.
    /// </summary>
    public static readonly DateTimeOffset DefaultStart = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

    /// <summary>Creates a clock at <see cref="DefaultStart"/> in UTC.</summary>
    /// <returns>A new clock. It only moves when the test advances it.</returns>
    public static FakeTimeProvider Create() => Create(DefaultStart);

    /// <summary>Creates a clock at the given instant, with UTC as the local time zone.</summary>
    /// <param name="start">The instant the clock starts at.</param>
    /// <returns>A new clock. It only moves when the test advances it.</returns>
    public static FakeTimeProvider Create(DateTimeOffset start)
    {
        var clock = new FakeTimeProvider(start);
        clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        return clock;
    }
}

/// <summary>Readable ways to move a <see cref="FakeTimeProvider"/> forward.</summary>
public static class FakeTimeProviderExtensions
{
    /// <summary>Advances the clock by a number of minutes and fires any timers that fall due.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="minutes">The number of minutes. Must not be negative.</param>
    /// <returns>The clock's new time.</returns>
    public static DateTimeOffset AdvanceMinutes(this FakeTimeProvider clock, double minutes) =>
        clock.AdvanceBy(TimeSpan.FromMinutes(minutes));

    /// <summary>Advances the clock by a number of hours and fires any timers that fall due.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="hours">The number of hours. Must not be negative.</param>
    /// <returns>The clock's new time.</returns>
    public static DateTimeOffset AdvanceHours(this FakeTimeProvider clock, double hours) =>
        clock.AdvanceBy(TimeSpan.FromHours(hours));

    /// <summary>Advances the clock by a number of days and fires any timers that fall due.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="days">The number of days. Must not be negative.</param>
    /// <returns>The clock's new time.</returns>
    public static DateTimeOffset AdvanceDays(this FakeTimeProvider clock, double days) =>
        clock.AdvanceBy(TimeSpan.FromDays(days));

    /// <summary>Moves the clock forward to an instant and fires any timers that fall due.</summary>
    /// <param name="clock">The clock.</param>
    /// <param name="instant">The target instant. Must not be earlier than the clock's current time.</param>
    /// <returns>The clock's new time.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The instant is in the clock's past.</exception>
    public static DateTimeOffset AdvanceTo(this FakeTimeProvider clock, DateTimeOffset instant)
    {
        ArgumentNullException.ThrowIfNull(clock);

        var now = clock.GetUtcNow();
        if (instant < now)
        {
            throw new ArgumentOutOfRangeException(
                nameof(instant), instant, $"A test clock only moves forward; it is already at {now:O}.");
        }

        return clock.AdvanceBy(instant - now);
    }

    private static DateTimeOffset AdvanceBy(this FakeTimeProvider clock, TimeSpan delta)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);

        clock.Advance(delta);
        return clock.GetUtcNow();
    }
}
