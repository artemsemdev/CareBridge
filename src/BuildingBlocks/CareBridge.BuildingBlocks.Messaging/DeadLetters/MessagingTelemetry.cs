using System.Diagnostics.Metrics;

namespace CareBridge.BuildingBlocks.Messaging.DeadLetters;

/// <summary>
/// The building block's own metrics. <see cref="CareBridgeMessagingExtensions.AddCareBridgeMessaging{TDbContext}"/>
/// registers the meter with OpenTelemetry, so the instruments appear in the Aspire dashboard (Metrics) next to
/// Wolverine's own <c>Wolverine</c> meter.
/// </summary>
public static class MessagingTelemetry
{
    /// <summary>The <see cref="Meter"/> name.</summary>
    public const string MeterName = "CareBridge.Messaging";

    /// <summary>
    /// The gauge of messages that are dead-lettered and not yet replayed or discarded, by store: the Wolverine table
    /// (<c>store=wolverine</c>) and the native Service Bus dead-letter queue of each subscription the context listens
    /// to (<c>store=servicebus</c>, with the subscription).
    /// </summary>
    public const string DeadLettersInstrument = "carebridge.messaging.dead_letters";

    /// <summary>The tag that names the dead-letter store.</summary>
    public const string StoreTag = "carebridge.dead_letter.store";

    /// <summary>The tag that names the Service Bus subscription (<c>topic/subscription</c>).</summary>
    public const string SubscriptionTag = "messaging.destination.subscription.name";

    /// <summary>The <see cref="StoreTag"/> value for Wolverine's <c>wolverine_dead_letters</c> table.</summary>
    public const string WolverineStore = "wolverine";

    /// <summary>The <see cref="StoreTag"/> value for a native Service Bus dead-letter queue.</summary>
    public const string ServiceBusStore = "servicebus";
}
