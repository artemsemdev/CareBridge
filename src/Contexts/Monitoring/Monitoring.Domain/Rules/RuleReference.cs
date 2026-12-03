using System.Globalization;

namespace Monitoring.Domain.Rules;

/// <summary>
/// The identity of one version of a rule: a stable id such as <c>threshold.heart-rate</c> or <c>trend.weight-gain</c>,
/// and the version of its definition. Every <see cref="RuleHit"/> carries it, so an alert can always be traced to the
/// exact thresholds that raised it, even after a later version changed them.
/// </summary>
public sealed record RuleReference
{
    internal RuleReference(string id, int version)
    {
        Id = id;
        Version = version;
    }

    /// <summary>Gets the rule id: <c>threshold.</c> or <c>trend.</c> and a kebab-case name. It never changes between versions.</summary>
    public string Id { get; }

    /// <summary>Gets the version of the definition, from 1.</summary>
    public int Version { get; }

    /// <summary>Gets the kind of rule, from the id's prefix.</summary>
    public RuleKind Kind => Id.StartsWith(RuleIds.TrendPrefix, StringComparison.Ordinal) ? RuleKind.Trend : RuleKind.Threshold;

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Id} v{Version}");
}

/// <summary>The kinds of rule the engine evaluates.</summary>
public enum RuleKind
{
    /// <summary>One reading against the severity bands of its type (<see cref="ThresholdRule"/>).</summary>
    Threshold,

    /// <summary>A change over a window of a case's readings (<see cref="TrendRule"/>).</summary>
    Trend,
}

/// <summary>The rule id prefixes, which say what kind of rule a definition is.</summary>
internal static class RuleIds
{
    public const string ThresholdPrefix = "threshold.";

    public const string TrendPrefix = "trend.";
}
