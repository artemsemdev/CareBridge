namespace Coordination.Integration.Tests.Infrastructure;

/// <summary>
/// The API's clock in the integration tests: a fake clock that runs with the wall clock and that a test can move forward.
/// It keeps running, unlike a frozen <c>FakeTimeProvider</c>, so the other tests of the shared API (and Wolverine's
/// scheduler, which runs on the wall clock) still see time pass; it never goes back, so instants the API already stored
/// stay in the past.
/// </summary>
public sealed class AdjustableClock : TimeProvider
{
    private long _offsetTicks;

    /// <summary>Gets how far the clock is ahead of the wall clock.</summary>
    public TimeSpan Offset => TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Offset;

    /// <summary>Moves the clock forward.</summary>
    /// <param name="by">How far; not negative.</param>
    /// <returns>The new current time.</returns>
    public DateTimeOffset Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);

        Interlocked.Add(ref _offsetTicks, by.Ticks);
        return GetUtcNow();
    }
}
