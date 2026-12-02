namespace CareBridge.Shared.Infrastructure.Eventing;

/// <summary>
/// The exchanges and queues of the legacy RabbitMQ event bus (#168). Every consumer declares its own queue, the retry
/// queue in front of it and the dead-letter queue behind it.
/// </summary>
/// <remarks>
/// <code>
/// carebridge.events (topic) ──routing key = event type──▶ &lt;queue&gt; ──▶ handler
///                                                           ▲             │ fails, attempts left
///                                   expired, dead-lettered  │             ▼
///                                   to "" with key &lt;queue&gt;  └──── &lt;queue&gt;.retry (per-message TTL)
///                                                                         │ fails, no attempts left
///                                                                         ▼
/// carebridge.events.dlx (direct) ──routing key = &lt;queue&gt;──▶ &lt;queue&gt;.dlq
/// </code>
/// A retry goes to this consumer's own retry queue through the default exchange, never back to the topic exchange,
/// which would fan the copy out to every other subscriber (ADR-016).
/// </remarks>
public static class EventBusTopology
{
    /// <summary>The topic exchange every event is published to, with the event type name as the routing key.</summary>
    public const string ExchangeName = "carebridge.events";

    /// <summary>The direct exchange that routes a dead letter to the dead-letter queue of the queue it failed in.</summary>
    public const string DeadLetterExchangeName = "carebridge.events.dlx";

    /// <summary>Returns the name of the queue that holds messages of <paramref name="queue"/> waiting for a retry.</summary>
    /// <param name="queue">The consumer's queue.</param>
    /// <returns><c>&lt;queue&gt;.retry</c>.</returns>
    public static string RetryQueueName(string queue) => $"{queue}.retry";

    /// <summary>Returns the name of the queue that holds the dead letters of <paramref name="queue"/>.</summary>
    /// <param name="queue">The consumer's queue.</param>
    /// <returns><c>&lt;queue&gt;.dlq</c>, bound to <see cref="DeadLetterExchangeName"/> with the routing key <paramref name="queue"/>.</returns>
    public static string DeadLetterQueueName(string queue) => $"{queue}.dlq";
}
