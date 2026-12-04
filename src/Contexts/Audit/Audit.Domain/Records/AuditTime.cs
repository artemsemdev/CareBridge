using System.Globalization;

namespace Audit.Domain.Records;

/// <summary>
/// Instants in the audit log: UTC at PostgreSQL's precision (microseconds), so the value the hash covers is exactly the
/// value the database stores and returns.
/// </summary>
public static class AuditTime
{
    private const long TicksPerMicrosecond = TimeSpan.TicksPerMillisecond / 1000;

    /// <summary>The text form the hash covers: ISO 8601 in UTC with six fractional digits.</summary>
    public const string CanonicalFormat = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffff'Z'";

    /// <summary>Returns the instant in UTC, truncated to whole microseconds.</summary>
    /// <param name="value">The instant.</param>
    /// <returns>The normalized instant.</returns>
    public static DateTimeOffset Normalize(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % TicksPerMicrosecond));
    }

    /// <summary>Returns the canonical text of an instant, after <see cref="Normalize"/>.</summary>
    /// <param name="value">The instant.</param>
    /// <returns>The text, for example <c>2026-12-04T09:30:00.123456Z</c>.</returns>
    public static string Format(DateTimeOffset value) =>
        Normalize(value).UtcDateTime.ToString(CanonicalFormat, CultureInfo.InvariantCulture);
}
