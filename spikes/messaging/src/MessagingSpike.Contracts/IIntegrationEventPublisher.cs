namespace MessagingSpike.Contracts;

/// <summary>
/// The thin seam application code uses to emit integration events. It deliberately exposes no
/// Wolverine (or any other library) types, so the messaging library can be swapped by replacing
/// one adapter instead of touching every endpoint and handler.
/// </summary>
/// <remarks>
/// Events are <b>staged</b> in the transactional outbox of the current unit of work. Nothing leaves
/// the process until <see cref="IUnitOfWork.CommitAsync"/> commits the business data and the outbox
/// rows in one database transaction; the relay then forwards them to the broker.
/// </remarks>
public interface IIntegrationEventPublisher
{
    /// <summary>Stage an event for publication when the unit of work commits.</summary>
    ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent;

    /// <summary>Stage an event that the broker delivers no earlier than <paramref name="deliverAt"/>.</summary>
    ValueTask ScheduleAsync<TEvent>(TEvent @event, DateTimeOffset deliverAt, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent;
}

/// <summary>Commits the business data and the staged outbox messages atomically, then flushes the outbox.</summary>
public interface IUnitOfWork
{
    Task CommitAsync(CancellationToken cancellationToken = default);
}
