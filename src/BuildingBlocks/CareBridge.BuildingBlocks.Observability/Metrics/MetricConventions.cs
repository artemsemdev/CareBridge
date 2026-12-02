using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace CareBridge.BuildingBlocks.Observability.Metrics;

/// <summary>
/// The naming, unit and tag rules for CareBridge metrics (docs/developer/observability.md, "Metric conventions").
/// <see cref="CareBridgeMeterExtensions"/> and <see cref="MetricTagKey"/> check them when a meter, an instrument or a
/// tag key is created, so a metric that breaks them fails at start-up and in the unit tests, never silently in
/// production.
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader><term>Rule</term><description>Example</description></listheader>
/// <item><term>Meters are named <c>CareBridge.&lt;Area&gt;</c>, PascalCase segments.</term>
/// <description><c>CareBridge.Monitoring</c></description></item>
/// <item><term>Instruments are named <c>carebridge.&lt;things&gt;.&lt;what happened&gt;</c>: lower case, dot-separated,
/// <c>_</c> inside a segment, at least three segments, at most 255 characters.</term>
/// <description><c>carebridge.alerts.raised</c></description></item>
/// <item><term>Units are UCUM: a <c>{annotation}</c> for counts, <c>s</c> for durations, <c>By</c> for sizes, <c>1</c>
/// for ratios.</term><description><c>{alert}</c></description></item>
/// <item><term>Tag keys are lower case and dot-separated, and never name personal data, free text or an
/// identifier.</term><description><c>carebridge.alert.severity</c></description></item>
/// <item><term>Tag values come from a bounded set: an enum member or a flag (<see cref="MetricTagKey"/>).</term>
/// <description><c>High</c></description></item>
/// </list>
/// </remarks>
public static partial class MetricConventions
{
    /// <summary>The longest instrument name OpenTelemetry accepts.</summary>
    public const int MaxInstrumentNameLength = 255;

    /// <summary>
    /// Words that must not appear as a segment of a tag key (split on <c>.</c> and <c>_</c>). They name personal data
    /// (PHI), free text, clinical readings or identifiers. Identifiers are unbounded, so each value would start a new
    /// time series, and they point at a person.
    /// </summary>
    public static IReadOnlySet<string> ForbiddenTagKeyTerms { get; } = new[]
    {
        "name", "patient", "person", "user", "email", "phone", "address", "birth", "dob", "mrn", "ssn",
        "recipient", "description", "title", "note", "notes", "comment", "subject", "body", "text", "message",
        "value", "reading", "id", "ids", "key", "token",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Returns whether <paramref name="name"/> is a valid CareBridge meter name.</summary>
    /// <param name="name">The meter name.</param>
    /// <returns><see langword="true"/> for names such as <c>CareBridge.Monitoring</c>.</returns>
    public static bool IsValidMeterName(string? name) => name is not null && MeterNamePattern().IsMatch(name);

    /// <summary>Returns whether <paramref name="name"/> is a valid CareBridge instrument name.</summary>
    /// <param name="name">The instrument name.</param>
    /// <returns><see langword="true"/> for names such as <c>carebridge.alerts.raised</c>.</returns>
    public static bool IsValidInstrumentName(string? name) =>
        name is not null && name.Length <= MaxInstrumentNameLength && InstrumentNamePattern().IsMatch(name);

    /// <summary>Returns whether <paramref name="unit"/> is an allowed UCUM unit.</summary>
    /// <param name="unit">The unit.</param>
    /// <returns><see langword="true"/> for <c>{alert}</c>, <c>s</c>, <c>By</c> and <c>1</c>.</returns>
    public static bool IsValidUnit(string? unit) => unit is not null && UnitPattern().IsMatch(unit);

    /// <summary>
    /// Returns whether <paramref name="key"/> is a valid tag key: lower case, dot-separated, and none of its segments is
    /// one of the <see cref="ForbiddenTagKeyTerms"/>.
    /// </summary>
    /// <param name="key">The tag key.</param>
    /// <returns><see langword="true"/> for keys such as <c>carebridge.alert.severity</c> or <c>error.type</c>.</returns>
    public static bool IsValidTagKey(string? key) =>
        key is not null
        && TagKeyPattern().IsMatch(key)
        && !key.Split(['.', '_']).Any(ForbiddenTagKeyTerms.Contains);

    internal static void EnsureValidMeterName(string name, string parameterName)
    {
        if (!IsValidMeterName(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a CareBridge meter name. Use 'CareBridge.<Area>' with PascalCase segments, for example 'CareBridge.Monitoring'.",
                parameterName);
        }
    }

    internal static void EnsureValidInstrumentName(string name, string parameterName)
    {
        if (!IsValidInstrumentName(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a CareBridge instrument name. Use 'carebridge.<things>.<what happened>' in lower case, for example 'carebridge.alerts.raised'.",
                parameterName);
        }
    }

    internal static void EnsureValidUnit(string unit, string parameterName)
    {
        if (!IsValidUnit(unit))
        {
            throw new ArgumentException(
                $"'{unit}' is not an allowed unit. Use a UCUM annotation such as '{{alert}}' for counts, 's' for durations, 'By' for sizes or '1' for ratios.",
                parameterName);
        }
    }

    internal static void EnsureValidTagKey(string key, string parameterName)
    {
        if (!IsValidTagKey(key))
        {
            throw new ArgumentException(
                $"'{key}' is not an allowed tag key. Use lower-case dot-separated segments, and never a name, free text, a reading or an identifier ({string.Join(", ", ForbiddenTagKeyTerms.Order(StringComparer.Ordinal))}).",
                parameterName);
        }
    }

    [GeneratedRegex(@"^CareBridge(\.[A-Z][A-Za-z0-9]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex MeterNamePattern();

    [GeneratedRegex(@"^carebridge(\.[a-z][a-z0-9_]*){2,}$", RegexOptions.CultureInvariant)]
    private static partial Regex InstrumentNamePattern();

    [GeneratedRegex(@"^(\{[a-z][a-z_]*\}|s|By|1)$", RegexOptions.CultureInvariant)]
    private static partial Regex UnitPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex TagKeyPattern();
}
