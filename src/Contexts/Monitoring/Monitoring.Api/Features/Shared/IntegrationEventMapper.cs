using System.Diagnostics;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Features.Shared;

/// <summary>
/// Maps the aggregates' domain events to the context's integration events (Monitoring.Contracts). Domain events are
/// in-process facts; integration events are the contract other contexts consume, PHI-minimized
/// (docs/architecture/event-contract-policy.md, section 4). <see cref="ObservationIngestion"/> dequeues the domain events
/// before the commit, maps them here and stages the result with <see cref="IIntegrationEventPublisher"/>, so the events
/// and the observations are saved in one transaction.
/// </summary>
/// <remarks>
/// <see cref="ObservationRecorded"/> becomes <see cref="Published.ObservationRecorded"/> without the value and the unit:
/// the reading stays in monitoring.
/// </remarks>
internal static class IntegrationEventMapper
{
    /// <summary>Maps domain events, in order, to the integration events they publish.</summary>
    /// <param name="domainEvents">The dequeued domain events.</param>
    /// <returns>The integration events, in the order of the domain events.</returns>
    public static IReadOnlyList<IIntegrationEvent> Map(IEnumerable<IDomainEvent> domainEvents)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);

        return
        [
            .. domainEvents.Select(domainEvent => domainEvent switch
            {
                ObservationRecorded recorded => new Published.ObservationRecorded(
                    recorded.ObservationId, recorded.CaseId, recorded.ObservationCode, recorded.EffectiveAt, recorded.OccurredAt),
                _ => throw new UnreachableException($"The domain event {domainEvent.GetType().Name} has no integration event mapping."),
            }),
        ];
    }

    /// <summary>Stages integration events in the outbox of the current unit of work, in order.</summary>
    /// <param name="publisher">The publisher.</param>
    /// <param name="integrationEvents">The events.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every event is staged.</returns>
    public static async Task PublishAllAsync(
        this IIntegrationEventPublisher publisher,
        IEnumerable<IIntegrationEvent> integrationEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(integrationEvents);

        // Wolverine routes by the runtime type, so each event goes to its own topic.
        foreach (var integrationEvent in integrationEvents)
        {
            await publisher.PublishAsync(integrationEvent, cancellationToken);
        }
    }
}
