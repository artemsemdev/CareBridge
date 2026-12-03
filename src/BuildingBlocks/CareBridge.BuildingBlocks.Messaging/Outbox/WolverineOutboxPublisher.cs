using System.Globalization;
using CareBridge.BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace CareBridge.BuildingBlocks.Messaging.Outbox;

/// <summary>
/// The only implementation of the seam (ADR-016 §4). It stages events in Wolverine's EF Core outbox, which is enrolled in
/// the same <typeparamref name="TDbContext"/>, and therefore the same database transaction, as the business data.
/// </summary>
/// <remarks>
/// Besides Wolverine's own envelope properties (<c>MessageId</c> = envelope id, the versioned <c>message-type</c> alias,
/// <c>parent-id</c> = W3C <c>traceparent</c>), every event carries the CloudEvents attributes that the envelope policy
/// maps to application properties (docs/architecture/event-contract-policy.md §2): see <see cref="CloudEventProperties"/>.
/// </remarks>
/// <typeparam name="TDbContext">The context's <see cref="DbContext"/>.</typeparam>
/// <param name="outbox">Wolverine's outbox for the scoped context.</param>
/// <param name="clock">The clock for the CloudEvents <c>time</c> attribute.</param>
internal sealed class WolverineOutboxPublisher<TDbContext>(IDbContextOutbox<TDbContext> outbox, TimeProvider clock)
    : IIntegrationEventPublisher, IUnitOfWork
    where TDbContext : DbContext
{
    public ValueTask PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        cancellationToken.ThrowIfCancellationRequested();

        return outbox.PublishAsync(integrationEvent, CreateDeliveryOptions(integrationEvent, scheduledTime: null));
    }

    public ValueTask ScheduleAsync<TEvent>(TEvent integrationEvent, DateTimeOffset deliverAt, CancellationToken cancellationToken = default)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        cancellationToken.ThrowIfCancellationRequested();

        return outbox.PublishAsync(integrationEvent, CreateDeliveryOptions(integrationEvent, deliverAt));
    }

    // One database transaction: the business rows and the wolverine_outgoing_envelopes rows. After the commit the
    // envelopes are handed to the sending agent. If the broker is down or the process dies after the commit, the
    // durability agent relays the persisted envelopes later.
    public Task CommitAsync(CancellationToken cancellationToken = default) =>
        outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);

    private DeliveryOptions CreateDeliveryOptions<TEvent>(TEvent integrationEvent, DateTimeOffset? scheduledTime)
        where TEvent : class, IIntegrationEvent
    {
        var options = new DeliveryOptions { ScheduledTime = scheduledTime };
        CloudEventProperties.Apply(options.Headers, IntegrationEventDescriptor.For(integrationEvent.GetType()), clock.GetUtcNow());
        return options;
    }
}

/// <summary>
/// The application property names of the CloudEvents attributes on Service Bus messages, following the CloudEvents
/// AMQP binding (<c>cloudEvents:</c> prefix). The id travels as the message id, the trace context as <c>parent-id</c>.
/// </summary>
public static class CloudEventProperties
{
    /// <summary>CloudEvents <c>specversion</c>.</summary>
    public const string SpecVersion = "cloudEvents:specversion";

    /// <summary>CloudEvents <c>type</c>, without the version, for example <c>carebridge.care-management.case-opened</c>.</summary>
    public const string Type = "cloudEvents:type";

    /// <summary>CloudEvents <c>source</c>, for example <c>/carebridge/care-management</c>.</summary>
    public const string Source = "cloudEvents:source";

    /// <summary>CloudEvents extension <c>dataversion</c>: the payload version.</summary>
    public const string DataVersion = "cloudEvents:dataversion";

    /// <summary>CloudEvents <c>time</c>: when the event was staged, in UTC (ISO 8601).</summary>
    public const string Time = "cloudEvents:time";

    /// <summary>
    /// Writes the CloudEvents attributes of an event into envelope headers. <see cref="Time"/> is written only when it is
    /// missing, so the time an <see cref="IIntegrationEventPublisher"/> staged the event wins over a later stamp.
    /// </summary>
    /// <param name="headers">The headers of a Wolverine envelope or delivery options.</param>
    /// <param name="descriptor">The event's contract identity.</param>
    /// <param name="now">The time to record when none is set yet.</param>
    internal static void Apply(IDictionary<string, string?> headers, IntegrationEventDescriptor descriptor, DateTimeOffset now)
    {
        headers[SpecVersion] = IntegrationEventEnvelope.CloudEventsSpecVersion;
        headers[Type] = descriptor.Type;
        headers[Source] = descriptor.Source;
        headers[DataVersion] = descriptor.Version.ToString(CultureInfo.InvariantCulture);
        if (!headers.TryGetValue(Time, out var time) || string.IsNullOrEmpty(time))
        {
            headers[Time] = now.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        }
    }
}
