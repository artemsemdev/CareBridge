namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>
/// A clock whose current time has the precision of a PostgreSQL <c>timestamp with time zone</c>: whole microseconds.
/// </summary>
/// <remarks>
/// A command's response is built from the aggregate in memory, a later read from the row. On Linux the system clock
/// has 100-nanosecond ticks, which PostgreSQL rounds to microseconds, so without this clock a timestamp such as
/// <c>resolvedAt</c> in the response of <c>:skip</c> would differ from the same field in the next <c>GET</c>. Every
/// timestamp the domain records comes from <see cref="TimeProvider.GetUtcNow"/>, so truncating it here keeps the two
/// equal. Timers and time zones are those of the wrapped clock.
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
