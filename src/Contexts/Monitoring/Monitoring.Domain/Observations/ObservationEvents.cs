using Monitoring.Domain.Common;

namespace Monitoring.Domain.Observations;

/// <summary>
/// An observation was recorded. It carries what the rules engine (#70) needs to find the reading, not the reading itself:
/// the value stays on the aggregate.
/// </summary>
/// <param name="ObservationId">The observation.</param>
/// <param name="CaseId">The case it belongs to.</param>
/// <param name="ObservationCode">The LOINC code of its type.</param>
/// <param name="EffectiveAt">When the reading was taken.</param>
/// <param name="OccurredAt">When the context recorded it.</param>
public sealed record ObservationRecorded(
    Guid ObservationId,
    Guid CaseId,
    string ObservationCode,
    DateTimeOffset EffectiveAt,
    DateTimeOffset OccurredAt) : IDomainEvent;
