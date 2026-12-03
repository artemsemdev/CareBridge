using Monitoring.Domain.Common;

namespace Monitoring.Domain.Observations;

/// <summary>
/// When a reading was taken (FHIR's <c>effectiveDateTime</c>), as opposed to when the context received it. It may lie
/// at most <see cref="ClockSkew"/> after <c>now</c>, because a device clock that runs a little fast still sends real
/// readings, and at most <see cref="MaxAgeInDays"/> days before it, because post-discharge monitoring does not reach
/// further back and a device whose clock was reset reports dates such as 1970-01-01.
/// </summary>
/// <remarks>
/// The value is kept in UTC and to the whole microsecond: the precision of the store, so the time an ingestion returns
/// and the time a later read returns are the same.
/// </remarks>
public sealed record EffectiveTime
{
    /// <summary>The oldest reading, in days before now, that the context accepts.</summary>
    public const int MaxAgeInDays = 365;

    /// <summary>How far ahead of now a reading may be, for device clocks that run fast. The legacy service allowed the same.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private const long TicksPerMicrosecond = TimeSpan.TicksPerMillisecond / 1000;

    private EffectiveTime(DateTimeOffset value)
    {
        Value = value;
    }

    /// <summary>Gets the instant, in UTC, to the whole microsecond.</summary>
    public DateTimeOffset Value { get; }

    /// <summary>Creates an effective time from input.</summary>
    /// <param name="value">The instant, in any offset.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The effective time, or <see cref="DomainError.ValidationFailed"/> on <c>effectiveAt</c> when it is more than
    /// <see cref="ClockSkew"/> in the future or more than <see cref="MaxAgeInDays"/> days ago.
    /// </returns>
    public static Result<EffectiveTime> Create(DateTimeOffset value, DateTimeOffset now)
    {
        if (value > now + ClockSkew)
        {
            return new DomainError.ValidationFailed(
                "effectiveAt",
                $"The effective time cannot be in the future (a device clock may be at most {ClockSkew.TotalMinutes:0} minutes ahead).");
        }

        if (value < now.AddDays(-MaxAgeInDays))
        {
            return new DomainError.ValidationFailed("effectiveAt", $"The effective time cannot be more than {MaxAgeInDays} days ago.");
        }

        var utc = value.ToUniversalTime();
        return new EffectiveTime(utc.AddTicks(-(utc.Ticks % TicksPerMicrosecond)));
    }

    /// <inheritdoc/>
    public override string ToString() => Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
}
