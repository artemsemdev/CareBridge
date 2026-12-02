namespace MessagingSpike.Contracts;

/// <summary>
/// Marker for integration events: facts that cross a bounded-context boundary.
/// Payloads are PHI-minimized (identifiers and codes only, never names or free text).
/// </summary>
public interface IIntegrationEvent;

/// <summary>Published by the intake context in the same transaction that stores the intake.</summary>
public sealed record IntakeRegistered(Guid IntakeId, string Reference, DateTimeOffset RegisteredAt) : IIntegrationEvent;

/// <summary>Scheduled by the intake context: "follow up on this intake later".</summary>
public sealed record IntakeFollowUpDue(Guid IntakeId, DateTimeOffset DueAt) : IIntegrationEvent;
