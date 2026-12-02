using MessagingSpike.Contracts;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace MessagingSpike.Messaging;

/// <summary>
/// The only place application code meets Wolverine. Stages events in Wolverine's EF Core outbox,
/// which is enrolled in the same <typeparamref name="TDbContext"/> (and therefore the same database
/// transaction) as the business data.
/// </summary>
internal sealed class WolverineOutboxPublisher<TDbContext>(IDbContextOutbox<TDbContext> outbox)
    : IIntegrationEventPublisher, IUnitOfWork
    where TDbContext : DbContext
{
    public ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent
        => outbox.PublishAsync(@event);

    public ValueTask ScheduleAsync<TEvent>(TEvent @event, DateTimeOffset deliverAt, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent
        => outbox.PublishAsync(@event, new DeliveryOptions { ScheduledTime = deliverAt });

    // One DB transaction: business rows + wolverine_outgoing_envelopes rows. Then (best effort, after
    // commit) hand the envelopes to the sending agent. If the process dies or the broker is down
    // after the commit, the durability agent relays the persisted envelopes later.
    public Task CommitAsync(CancellationToken cancellationToken = default)
        => outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
}
