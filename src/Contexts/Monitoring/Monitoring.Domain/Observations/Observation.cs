using Monitoring.Domain.Common;

namespace Monitoring.Domain.Observations;

/// <summary>
/// One reading for one case: what was measured (<see cref="Type"/>, a LOINC code), the value in the type's UCUM unit,
/// when it was taken (<see cref="EffectiveAt"/>), where it came from (<see cref="Source"/>) and when the context recorded
/// it (<see cref="RecordedAt"/>).
/// </summary>
/// <remarks>
/// An observation is immutable once recorded: it has no state machine and no command after <see cref="Record"/>. A
/// wrong reading is followed by a correct one, not edited, so the history the rules engine (#70) evaluates is the
/// history that was received. The case is referenced by id only. Monitoring learns about cases from care-management's
/// events (#71), so ingestion does not check that the case exists; it never calls care-management (ADR-014).
/// </remarks>
public sealed class Observation : AggregateRoot
{
    private Observation(Guid id, Guid caseId, Measurement measurement, EffectiveTime effectiveAt, ObservationSource source, DateTimeOffset now)
        : base(id)
    {
        CaseId = caseId;
        Type = measurement.Type;
        Value = measurement.Value;
        Unit = measurement.Unit;
        EffectiveAt = effectiveAt.Value;
        Source = source;
        RecordedAt = now;
    }

#pragma warning disable CS8618 // The object-relational mapper sets every property when it materializes an observation.
    private Observation()
    {
    }
#pragma warning restore CS8618

    /// <summary>Gets the case the reading belongs to.</summary>
    public Guid CaseId { get; }

    /// <summary>Gets what was measured.</summary>
    public ObservationType Type { get; }

    /// <summary>Gets the value, in <see cref="Unit"/>, within the type's plausible range.</summary>
    public decimal Value { get; }

    /// <summary>Gets the UCUM code of the value's unit: the type's unit when the observation was recorded.</summary>
    public string Unit { get; }

    /// <summary>Gets when the reading was taken, in UTC.</summary>
    public DateTimeOffset EffectiveAt { get; }

    /// <summary>Gets where the reading came from.</summary>
    public ObservationSource Source { get; }

    /// <summary>Gets when the context recorded the reading.</summary>
    public DateTimeOffset RecordedAt { get; }

    /// <summary>Records a reading for a case and raises <see cref="ObservationRecorded"/>.</summary>
    /// <param name="caseId">The case. Never <see cref="Guid.Empty"/>.</param>
    /// <param name="measurement">The validated reading.</param>
    /// <param name="effectiveAt">When it was taken, already checked against <paramref name="now"/>.</param>
    /// <param name="source">Where it came from.</param>
    /// <param name="now">The current time.</param>
    /// <returns>
    /// The observation, or <see cref="DomainError.ValidationFailed"/> on <c>caseId</c> for an empty id, or on <c>source</c>
    /// for an undefined source.
    /// </returns>
    public static Result<Observation> Record(
        Guid caseId,
        Measurement measurement,
        EffectiveTime effectiveAt,
        ObservationSource source,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentNullException.ThrowIfNull(effectiveAt);

        if (caseId == Guid.Empty)
        {
            return new DomainError.ValidationFailed("caseId", "A case id is required.");
        }

        if (!Enum.IsDefined(source))
        {
            return new DomainError.ValidationFailed("source", "The source is not a known observation source.");
        }

        var observation = new Observation(Guid.CreateVersion7(now), caseId, measurement, effectiveAt, source, now);
        observation.Raise(new ObservationRecorded(observation.Id, caseId, observation.Type.Code, observation.EffectiveAt, now));
        return observation;
    }
}
