namespace CareBridge.BuildingBlocks.Messaging.DeadLetters;

/// <summary>One count of a context's dead letters, taken by the dead-letter monitor.</summary>
/// <param name="CountedAt">When the count was taken.</param>
/// <param name="Wolverine">Rows in Wolverine's <c>wolverine_dead_letters</c> table (handler failures).</param>
/// <param name="ServiceBus">
/// Messages in the native Service Bus dead-letter queue of each subscription the context listens to, keyed
/// <c>topic/subscription</c> (broker-level failures such as <c>MaxDeliveryCount</c> exceeded or TTL expiry). Counted by
/// peeking, so a queue with more than <see cref="DeadLetterMonitor.NativeCountCap"/> messages reports the cap.
/// </param>
public sealed record DeadLetterCounts(
    DateTimeOffset CountedAt,
    int Wolverine,
    IReadOnlyDictionary<string, int> ServiceBus)
{
    /// <summary>Gets the dead letters in all stores.</summary>
    public int Total => Wolverine + ServiceBus.Values.Sum();
}

/// <summary>Holds the latest <see cref="DeadLetterCounts"/> for the gauge and the health check.</summary>
public sealed class DeadLetterState
{
    private DeadLetterCounts? _latest;

    /// <summary>Gets the latest count, or <see langword="null"/> before the first one.</summary>
    public DeadLetterCounts? Latest => Volatile.Read(ref _latest);

    internal void Update(DeadLetterCounts counts) => Volatile.Write(ref _latest, counts);
}
