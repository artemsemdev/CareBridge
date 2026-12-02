using CareBridge.BuildingBlocks.Contracts;

namespace Messaging.Sample.Contracts;

/// <summary>The sample producer registered an intake. Published in the same transaction that stores the intake.</summary>
/// <param name="IntakeId">The intake.</param>
/// <param name="ReferenceCode">A synthetic, unique reference.</param>
/// <param name="RegisteredAt">When the intake was registered.</param>
[IntegrationEvent("carebridge.sample-producer.intake-registered", version: 1)]
public sealed record IntakeRegistered(Guid IntakeId, string ReferenceCode, DateTimeOffset RegisteredAt) : IIntegrationEvent;

/// <summary>Scheduled by the sample producer: follow up on the intake at <paramref name="DueAt"/>.</summary>
/// <param name="IntakeId">The intake.</param>
/// <param name="DueAt">When the follow-up is due; the broker delivers the event no earlier.</param>
[IntegrationEvent("carebridge.sample-producer.intake-follow-up-due", version: 1)]
public sealed record IntakeFollowUpDue(Guid IntakeId, DateTimeOffset DueAt) : IIntegrationEvent;

/// <summary>The context names of the sample, which are also their subscription names.</summary>
public static class SampleContexts
{
    /// <summary>The producing context.</summary>
    public const string Producer = "sample-producer";

    /// <summary>The consuming context.</summary>
    public const string Consumer = "sample-consumer";
}
