namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// What a context declared with <see cref="CareBridgeMessagingBuilder"/>, registered as a singleton. The dead-letter
/// monitor reads the subscriptions from it, and tests compare it with the AppHost topology.
/// </summary>
/// <param name="ContextName">The bounded context name.</param>
/// <param name="Published">The event types the context publishes.</param>
/// <param name="Subscribed">The event types the context consumes.</param>
public sealed record CareBridgeMessagingRegistration(
    string ContextName,
    IReadOnlyList<Type> Published,
    IReadOnlyList<Type> Subscribed)
{
    /// <summary>Gets the topics the context sends to.</summary>
    public IReadOnlyList<string> Topics => [.. Published.Select(MessagingTopology.TopicFor)];

    /// <summary>Gets the subscriptions the context listens to, as topic and subscription name.</summary>
    public IReadOnlyList<(string Topic, string Subscription)> Subscriptions =>
        [.. Subscribed.Select(type => (MessagingTopology.TopicFor(type), MessagingTopology.SubscriptionFor(ContextName)))];
}
