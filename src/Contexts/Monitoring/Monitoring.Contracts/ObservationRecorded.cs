using CareBridge.BuildingBlocks.Contracts;

namespace Monitoring.Contracts;

/// <summary>
/// Published when monitoring records an observation, in the same transaction as the observation (transactional outbox).
/// A batch publishes one event per observation.
/// </summary>
/// <remarks>
/// PHI minimization (docs/architecture/event-contract-policy.md, section 4): the event says that a reading of a kind was
/// taken for a case, not what it was. The value and unit stay in the context: rule evaluation runs inside monitoring
/// (ADR-014), so no other context needs the reading, and audit and insights record and count the fact. A screen that
/// shows the value reads it from monitoring through the BFF. The type is the LOINC code rather than an enum, because the
/// catalog of observation types will grow (a new code is an additive change of the documented code set, a new enum value
/// would be a breaking change of this contract).
/// </remarks>
/// <param name="ObservationId">The observation.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="ObservationCode">The LOINC code of what was measured, for example <c>8867-4</c> (heart rate): one of the codes in monitoring's observation type catalog.</param>
/// <param name="EffectiveAt">When the reading was taken, in UTC (FHIR's <c>effectiveDateTime</c>).</param>
/// <param name="RecordedAt">When monitoring recorded it, in UTC.</param>
[IntegrationEvent("carebridge.monitoring.observation-recorded", version: 1)]
public sealed record ObservationRecorded(
    Guid ObservationId,
    Guid CaseId,
    string ObservationCode,
    DateTimeOffset EffectiveAt,
    DateTimeOffset RecordedAt) : IIntegrationEvent;
