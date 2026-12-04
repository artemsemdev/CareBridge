using CareBridge.Bff.Live;
using CareBridge.BuildingBlocks.Contracts;
using Coordination.Contracts;
using Monitoring.Contracts;
using Notifications.Contracts;

namespace Bff.Tests.Infrastructure;

/// <summary>
/// The integration events the live hub consumes, built from the contexts' own contracts and serialized as on the wire
/// (<see cref="IntegrationEventJson.Options"/>), with synthetic ids.
/// </summary>
public static class LiveEvents
{
    /// <summary>Serializes an event as Wolverine puts it in a Service Bus message's body.</summary>
    /// <param name="event">The event.</param>
    /// <returns>The body.</returns>
    public static BinaryData Body(IIntegrationEvent @event) =>
        BinaryData.FromBytes(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(@event, @event.GetType(), IntegrationEventJson.Options));

    /// <summary>The topic of an event type.</summary>
    /// <param name="eventType">The event type.</param>
    /// <returns>Its versioned message type name.</returns>
    public static string TopicOf(Type eventType) => IntegrationEventDescriptor.For(eventType).MessageTypeName;

    /// <summary>A raised alert from a reading.</summary>
    /// <param name="severity">Its severity.</param>
    /// <returns>The event.</returns>
    public static AlertRaised AlertRaised(AlertSeverity severity = AlertSeverity.High) =>
        new(Guid.NewGuid(), Guid.NewGuid(), AlertType.Threshold, severity, DateTimeOffset.UtcNow, "threshold.heart-rate", 1, ObservationId: Guid.NewGuid());

    /// <summary>An in-app notification to <paramref name="recipient"/>.</summary>
    /// <param name="recipient">The recipient's subject.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The event.</returns>
    public static NotificationSent NotificationSent(string recipient, NotificationChannel channel = NotificationChannel.InApp) =>
        new(Guid.NewGuid(), channel, recipient, "alert-raised", DateTimeOffset.UtcNow, Guid.NewGuid(), Guid.NewGuid());

    /// <summary>A task assigned to the user with <paramref name="assigneeUserId"/>.</summary>
    /// <param name="assigneeUserId">The assignee's user id.</param>
    /// <returns>The event.</returns>
    public static TaskAssigned TaskAssigned(Guid assigneeUserId) =>
        new(Guid.NewGuid(), Guid.NewGuid(), assigneeUserId, TaskPriority.Urgent, DateTimeOffset.UtcNow.AddHours(4), DateTimeOffset.UtcNow);

    /// <summary>Sends an event through the BFF's dispatcher, as the Service Bus listener does.</summary>
    /// <param name="dispatcher">The BFF's dispatcher.</param>
    /// <param name="event">The event.</param>
    /// <returns>The number of pushes.</returns>
    public static Task<int> DispatchAsync(this LiveEventDispatcher dispatcher, IIntegrationEvent @event)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(@event);

        return dispatcher.DispatchAsync(TopicOf(@event.GetType()), Body(@event), TestContext.Current.CancellationToken);
    }
}
