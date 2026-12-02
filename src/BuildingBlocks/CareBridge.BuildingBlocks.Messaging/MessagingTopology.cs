using System.Text.RegularExpressions;
using CareBridge.BuildingBlocks.Contracts;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// The Service Bus topology convention (ADR-016 §2): one <b>topic per integration event type and version</b>, named
/// after the event's versioned message type name, and one <b>subscription per consuming bounded context</b>, named
/// after the context.
/// </summary>
/// <remarks>
/// <para>
/// Topics and subscriptions are declared in infrastructure-as-code (the AppHost locally through
/// <c>CareBridge.Hosting</c>, Bicep in Azure). Services only send and receive: Wolverine's auto-provisioning stays off,
/// so they need the <i>Azure Service Bus Data Sender/Receiver</i> roles only. Both sides derive the names from
/// <see cref="IntegrationEventDescriptor.MessageTypeName"/>, and a test checks that they match (ADR-016 risk 6).
/// </para>
/// <para>
/// Example: <c>[IntegrationEvent("carebridge.care-management.case-opened", version: 1)]</c> is published to the topic
/// <c>carebridge.care-management.case-opened.v1</c>, and the monitoring context reads it from that topic's
/// subscription <c>monitoring</c>. A new version is a new topic, so consumers move to it independently.
/// </para>
/// </remarks>
public static partial class MessagingTopology
{
    /// <summary>The longest subscription name Service Bus accepts.</summary>
    public const int MaxSubscriptionNameLength = 50;

    /// <summary>The longest topic name Service Bus accepts.</summary>
    public const int MaxTopicNameLength = 260;

    /// <summary>Gets the topic of <typeparamref name="TEvent"/>.</summary>
    /// <typeparam name="TEvent">The integration event type.</typeparam>
    /// <returns>The topic name, for example <c>carebridge.care-management.case-opened.v1</c>.</returns>
    public static string TopicFor<TEvent>()
        where TEvent : class, IIntegrationEvent => TopicFor(typeof(TEvent));

    /// <summary>Gets the topic of an integration event type.</summary>
    /// <param name="eventType">The integration event type.</param>
    /// <returns>The topic name: the event's versioned message type name.</returns>
    /// <exception cref="InvalidOperationException">The type does not declare a valid contract identity.</exception>
    public static string TopicFor(Type eventType) => IntegrationEventDescriptor.For(eventType).MessageTypeName;

    /// <summary>Gets the subscription of a consuming bounded context.</summary>
    /// <param name="consumingContext">The context name in kebab case, for example <c>monitoring</c>.</param>
    /// <returns>The subscription name, which is the context name.</returns>
    /// <exception cref="ArgumentException">The name is not lowercase kebab case or is too long.</exception>
    public static string SubscriptionFor(string consumingContext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumingContext);

        return IsValidContextName(consumingContext) && consumingContext.Length <= MaxSubscriptionNameLength
            ? consumingContext
            : throw new ArgumentException(
                $"\"{consumingContext}\" is not a valid context name: use lowercase kebab case (for example "
                + $"care-management), at most {MaxSubscriptionNameLength} characters.",
                nameof(consumingContext));
    }

    /// <summary>Checks whether a name is a lowercase kebab-case context name.</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when the name is valid.</returns>
    public static bool IsValidContextName(string? name) => name is not null && ContextNamePattern().IsMatch(name);

    [GeneratedRegex("^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex ContextNamePattern();
}
