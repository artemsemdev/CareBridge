namespace CareBridge.BuildingBlocks.Observability.Metrics;

/// <summary>
/// A checked metric tag key. Values can only be enum members or flags, so every tag has a small, fixed set of values
/// (bounded cardinality) and cannot carry free text, identifiers or other personal data. Create keys once, as
/// <c>static readonly</c> fields; <see cref="Create"/> checks the key against <see cref="MetricConventions"/>.
/// </summary>
public sealed class MetricTagKey
{
    /// <summary>The value recorded for an enum value that is not a defined member, as in the OpenTelemetry conventions.</summary>
    public const string OtherValue = "_OTHER";

    private MetricTagKey(string name) => Name = name;

    /// <summary>Gets the tag key, for example <c>carebridge.alert.severity</c>.</summary>
    public string Name { get; }

    /// <summary>Creates a tag key.</summary>
    /// <param name="name">The key: lower case, dot-separated, never a name, free text, a reading or an identifier.</param>
    /// <returns>The key.</returns>
    /// <exception cref="ArgumentException">The key breaks <see cref="MetricConventions"/>.</exception>
    public static MetricTagKey Create(string name)
    {
        MetricConventions.EnsureValidTagKey(name, nameof(name));
        return new MetricTagKey(name);
    }

    /// <summary>Tags a measurement with an enum member's name.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value; an undefined value is recorded as <see cref="OtherValue"/>.</param>
    /// <returns>The tag.</returns>
    public KeyValuePair<string, object?> With<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        new(Name, Enum.IsDefined(value) ? value.ToString() : OtherValue);

    /// <summary>Tags a measurement with a flag.</summary>
    /// <param name="value">The flag.</param>
    /// <returns>The tag.</returns>
    public KeyValuePair<string, object?> With(bool value) => new(Name, value);

    /// <inheritdoc />
    public override string ToString() => Name;
}
