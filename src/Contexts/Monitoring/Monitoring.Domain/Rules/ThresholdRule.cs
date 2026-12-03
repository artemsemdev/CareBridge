using Monitoring.Domain.Observations;

namespace Monitoring.Domain.Rules;

/// <summary>Which side of its limit a threshold band covers.</summary>
public enum ThresholdDirection
{
    /// <summary>Values strictly above the limit.</summary>
    Above,

    /// <summary>Values strictly below the limit.</summary>
    Below,
}

/// <summary>
/// One severity band of a <see cref="ThresholdRule"/>: every value strictly above (or strictly below) <see cref="Limit"/>
/// is at least <see cref="Severity"/>. The limit itself is not in the band, as in the legacy evaluator: a systolic
/// pressure of 140 mm[Hg] is normal, 141 is elevated.
/// </summary>
public sealed class ThresholdBand
{
    internal ThresholdBand(Severity severity, ThresholdDirection direction, decimal limit, string title)
    {
        Severity = severity;
        Direction = direction;
        Limit = limit;
        Title = title;
    }

    /// <summary>Gets the severity of a value in the band.</summary>
    public Severity Severity { get; }

    /// <summary>Gets which side of the limit the band covers.</summary>
    public ThresholdDirection Direction { get; }

    /// <summary>Gets the limit, in the type's unit. Not part of the band.</summary>
    public decimal Limit { get; }

    /// <summary>Gets the title of a hit in this band, for example <c>Critical systolic blood pressure</c>.</summary>
    public string Title { get; }

    /// <summary>Gets a value indicating whether a value lies in the band.</summary>
    /// <param name="value">The value, in the type's unit.</param>
    /// <returns><see langword="true"/> when the value is strictly beyond the limit on the band's side.</returns>
    public bool Contains(decimal value) => Direction == ThresholdDirection.Above ? value > Limit : value < Limit;
}

/// <summary>
/// Evaluates one reading against the severity bands of its observation type. The most severe band that contains the
/// value wins; a value in no band (the normal range, <see cref="NormalLow"/> to <see cref="NormalHigh"/>, both included)
/// is no hit.
/// </summary>
/// <remarks>
/// The loader guarantees what makes the rule safe to reason about: within a direction a band further out is strictly
/// more severe, so a more extreme value is never less severe, and every <see cref="ThresholdDirection.Below"/> limit is
/// at most every <see cref="ThresholdDirection.Above"/> limit, so a normal range exists and never raises a hit.
/// </remarks>
public sealed class ThresholdRule
{
    internal ThresholdRule(RuleReference reference, string title, ObservationType observationType, string basis, IReadOnlyList<ThresholdBand> bands)
    {
        Reference = reference;
        Title = title;
        ObservationType = observationType;
        Basis = basis;

        // Most severe first, so the first band that contains a value is the one that wins.
        Bands = [.. bands.OrderByDescending(band => band.Severity).ThenBy(band => band.Direction)];
        NormalLow = bands.Where(band => band.Direction == ThresholdDirection.Below).Select(band => (decimal?)band.Limit).Max() ?? observationType.Minimum;
        NormalHigh = bands.Where(band => band.Direction == ThresholdDirection.Above).Select(band => (decimal?)band.Limit).Min() ?? observationType.Maximum;
    }

    /// <summary>Gets the rule's id and version.</summary>
    public RuleReference Reference { get; }

    /// <summary>Gets what the rule checks, for people.</summary>
    public string Title { get; }

    /// <summary>Gets the observation type the rule evaluates.</summary>
    public ObservationType ObservationType { get; }

    /// <summary>Gets where the thresholds come from: the legacy rule, a guideline, a clinical decision.</summary>
    public string Basis { get; }

    /// <summary>Gets the bands, most severe first.</summary>
    public IReadOnlyList<ThresholdBand> Bands { get; }

    /// <summary>Gets the lowest normal value: the highest <see cref="ThresholdDirection.Below"/> limit, or the plausible minimum.</summary>
    public decimal NormalLow { get; }

    /// <summary>Gets the highest normal value: the lowest <see cref="ThresholdDirection.Above"/> limit, or the plausible maximum.</summary>
    public decimal NormalHigh { get; }

    /// <summary>Finds the band that decides a value's severity: the most severe band that contains it.</summary>
    /// <param name="value">The value, in the type's unit.</param>
    /// <returns>The band, or <see langword="null"/> for a normal value.</returns>
    public ThresholdBand? Match(decimal value) => Bands.FirstOrDefault(band => band.Contains(value));

    /// <summary>Evaluates a reading.</summary>
    /// <param name="observation">The reading. Its type must be <see cref="ObservationType"/>.</param>
    /// <param name="now">When the rule is evaluated.</param>
    /// <returns>The hit, or <see langword="null"/> when the value is normal.</returns>
    /// <exception cref="ArgumentException">The reading is of another type.</exception>
    public RuleHit? Evaluate(Observation observation, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.Type != ObservationType)
        {
            throw new ArgumentException($"{Reference} evaluates {ObservationType.Code}, not {observation.Type.Code}.", nameof(observation));
        }

        if (Match(observation.Value) is not { } band)
        {
            return null;
        }

        var unit = ObservationType.Unit;
        var side = band.Direction == ThresholdDirection.Above ? "above" : "below";
        return new RuleHit(
            Reference,
            band.Severity,
            ObservationType,
            observation.CaseId,
            observation.Id,
            band.Title,
            $"{ObservationType.Display} of {RuleText.Format(observation.Value)} {unit} is {side} {RuleText.Format(band.Limit)} {unit}.",
            new RuleEvidence([EvidenceReading.Of(observation)], band.Limit, change: null, window: null),
            now);
    }
}
