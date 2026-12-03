using System.Globalization;

namespace Monitoring.Domain.Rules;

/// <summary>How hit descriptions write numbers and windows: invariant culture, no trailing zeros.</summary>
internal static class RuleText
{
    /// <summary>Writes a value with at most two decimal places and no trailing zeros: <c>195</c>, <c>38.6</c>, <c>2.25</c>.</summary>
    public static string Format(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes a window as the criteria titles do: up to 48 hours, or any part of a day, in hours (<c>48 hours</c>),
    /// longer whole days in days (<c>7 days</c>).
    /// </summary>
    public static string Format(TimeSpan window) =>
        window.TotalHours > 48 && window.TotalHours % 24 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{window.TotalDays:0} days")
            : string.Create(CultureInfo.InvariantCulture, $"{window.TotalHours:0} hour{(window.TotalHours == 1 ? string.Empty : "s")}");

    /// <summary>Writes an instant in UTC to the minute, for example <c>2026-01-12 07:05 UTC</c>.</summary>
    public static string Format(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
