using CareBridge.BuildingBlocks.Contracts;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// Stages integration events in the transactional outbox of the current unit of work (ADR-016 §4). It exposes no
/// Wolverine types, so endpoints and application services do not depend on the messaging library.
/// </summary>
/// <remarks>
/// <para>
/// Nothing leaves the process until <see cref="IUnitOfWork.CommitAsync"/> commits the business data and the staged
/// envelopes in one database transaction. After the commit Wolverine relays the envelopes to the event's Service Bus
/// topic; if the broker is unreachable or the process stops, the durability agent relays them later. A rolled-back
/// transaction publishes nothing.
/// </para>
/// <para>
/// The interface lives in the messaging building block, not in a context's Domain project: Domain stays free of
/// infrastructure (ADR-014), and the code that publishes integration events is the context's Api (endpoints and
/// application services), which may reference building blocks.
/// </para>
/// </remarks>
public interface IIntegrationEventPublisher
{
    /// <summary>Stages <paramref name="integrationEvent"/> for publication when the unit of work commits.</summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is staged.</returns>
    ValueTask PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent;

    /// <summary>
    /// Stages <paramref name="integrationEvent"/> for publication when the unit of work commits; the broker delivers it
    /// no earlier than <paramref name="deliverAt"/> (Service Bus native scheduling).
    /// </summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="deliverAt">The earliest delivery time.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when the event is staged.</returns>
    ValueTask ScheduleAsync<TEvent>(TEvent integrationEvent, DateTimeOffset deliverAt, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent;
}
