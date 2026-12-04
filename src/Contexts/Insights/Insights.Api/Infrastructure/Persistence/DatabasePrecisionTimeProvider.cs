namespace Insights.Api.Infrastructure.Persistence;

/// <summary>
/// A clock whose current time has the precision of a PostgreSQL <c>timestamp with time zone</c>: whole microseconds.
/// </summary>
/// <remarks>
/// On Linux the system clock has 100-nanosecond ticks, which PostgreSQL rounds to microseconds. Insights stamps the
/// archive (<c>archived_at</c>), the rebuild log and the <c>asOf</c> of its answers with this clock, so an instant it
/// reports is exactly the one it stored and compared against. Timers and time zones are those of the wrapped clock.
/// </remarks>
/// <param name="inner">The clock to truncate, normally <see cref="TimeProvider.System"/>.</param>
internal sealed class DatabasePrecisionTimeProvider(TimeProvider inner) : TimeProvider
{
    /// <summary>The number of ticks in one microsecond, the precision of PostgreSQL timestamps.</summary>
    private const long TicksPerMicrosecond = TimeSpan.TicksPerMillisecond / 1000;

    /// <inheritdoc />
    public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

    /// <inheritdoc />
    public override long TimestampFrequency => inner.TimestampFrequency;

    /// <summary>Truncates a time to whole microseconds.</summary>
    /// <param name="value">The time.</param>
    /// <returns>The time without its sub-microsecond ticks.</returns>
    public static DateTimeOffset Truncate(DateTimeOffset value) =>
        value.AddTicks(-(value.Ticks % TicksPerMicrosecond));

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => Truncate(inner.GetUtcNow());

    /// <inheritdoc />
    public override long GetTimestamp() => inner.GetTimestamp();

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        inner.CreateTimer(callback, state, dueTime, period);
}
