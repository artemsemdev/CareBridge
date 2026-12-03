using Monitoring.Domain.Common;

namespace Monitoring.Domain.Observations;

/// <summary>
/// A reading of one <see cref="ObservationType"/>: a value in the type's UCUM unit, inside the type's plausible range,
/// with at most <see cref="MaxDecimalPlaces"/> decimal places.
/// </summary>
/// <remarks>
/// The unit is checked before the value, because a range only means something in its own unit: <c>98.6</c> is a
/// plausible temperature in <c>[degF]</c> and an implausible one in <c>Cel</c>. The context converts nothing; a feed in
/// another unit converts before it sends, so what is stored is exactly what was sent.
/// </remarks>
public sealed record Measurement
{
    /// <summary>
    /// The most decimal places a value may have. Home devices report at most tenths (weight, temperature); hundredths
    /// leave room for a converted reading. A value with more is refused rather than silently rounded.
    /// </summary>
    public const int MaxDecimalPlaces = 2;

    private Measurement(ObservationType type, decimal value)
    {
        Type = type;
        Value = value;
    }

    /// <summary>Gets what was measured.</summary>
    public ObservationType Type { get; }

    /// <summary>Gets the value, in <see cref="Unit"/>.</summary>
    public decimal Value { get; }

    /// <summary>Gets the UCUM code of the unit: always the type's unit.</summary>
    public string Unit => Type.Unit;

    /// <summary>Creates a measurement from input.</summary>
    /// <param name="type">The observation type.</param>
    /// <param name="value">The value.</param>
    /// <param name="unit">The UCUM code of the value's unit. Leading and trailing white space is removed; the match is exact.</param>
    /// <returns>
    /// The measurement, or <see cref="DomainError.ValidationFailed"/> on <c>unit</c> when the unit is not the type's, or on
    /// <c>value</c> when the value is outside the plausible range or has too many decimal places.
    /// </returns>
    public static Result<Measurement> Create(ObservationType type, decimal value, string? unit)
    {
        ArgumentNullException.ThrowIfNull(type);

        var trimmed = unit?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new DomainError.ValidationFailed("unit", $"A unit is required: {type.Display} is recorded in {type.Unit} (UCUM).");
        }

        if (!string.Equals(trimmed, type.Unit, StringComparison.Ordinal))
        {
            return new DomainError.ValidationFailed("unit", $"{type.Display} is recorded in {type.Unit} (UCUM, case-sensitive); convert the value first.");
        }

        if (!type.IsPlausible(value))
        {
            return new DomainError.ValidationFailed(
                "value",
                $"The value is not a plausible {type.Display}: it must be from {type.Minimum} to {type.Maximum} {type.Unit}.");
        }

        if (decimal.Round(value, MaxDecimalPlaces) != value)
        {
            return new DomainError.ValidationFailed("value", $"A value has at most {MaxDecimalPlaces} decimal places.");
        }

        return new Measurement(type, value);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Value.ToString(System.Globalization.CultureInfo.InvariantCulture)} {Unit}";
}
