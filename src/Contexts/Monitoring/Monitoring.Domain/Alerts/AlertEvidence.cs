using Monitoring.Domain.Rules;

namespace Monitoring.Domain.Alerts;

/// <summary>
/// What the rule decided on when it raised a rule alert, copied from the first hit's <see cref="RuleEvidence"/>: the
/// readings (values and units: PHI), the limit and, for a trend, the change and the window. It is the clinician's "why",
/// so it never changes after the alert is raised: a repeat hit is counted on the alert, its evidence is not merged in.
/// </summary>
/// <param name="Readings">The readings, oldest first: the one reading of a threshold hit; the baseline and the anchor of a trend hit.</param>
/// <param name="Limit">The limit that was crossed, in the readings' unit.</param>
/// <param name="Change">The change a trend rule measured, or <see langword="null"/> for a threshold hit.</param>
/// <param name="WindowStart">The start of the trend's window, or <see langword="null"/> for a threshold hit.</param>
/// <param name="WindowEnd">The end of the trend's window (the anchor's effective time), or <see langword="null"/>.</param>
public sealed record AlertEvidence(
    IReadOnlyList<AlertEvidenceReading> Readings,
    decimal Limit,
    decimal? Change,
    DateTimeOffset? WindowStart,
    DateTimeOffset? WindowEnd)
{
    /// <summary>Copies a hit's evidence.</summary>
    /// <param name="evidence">The evidence.</param>
    /// <returns>The alert's evidence.</returns>
    public static AlertEvidence From(RuleEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return new AlertEvidence(
            [.. evidence.Readings.Select(reading => new AlertEvidenceReading(reading.ObservationId, reading.Value, reading.Unit, reading.EffectiveAt))],
            evidence.Limit,
            evidence.Change,
            evidence.Window?.Start,
            evidence.Window?.End);
    }
}

/// <summary>One reading in an alert's evidence.</summary>
/// <param name="ObservationId">The observation.</param>
/// <param name="Value">The value, in <paramref name="Unit"/>.</param>
/// <param name="Unit">The UCUM unit.</param>
/// <param name="EffectiveAt">When the reading was taken.</param>
public sealed record AlertEvidenceReading(Guid ObservationId, decimal Value, string Unit, DateTimeOffset EffectiveAt);
