using System.Security.Cryptography;
using System.Text;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Azure.Provisioning.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helpers for messaging (#39, ADR-016): the Service Bus namespace (the emulator locally) and the topology
/// convention, one topic per integration event version and one subscription per consuming context. The services only
/// send and receive; this declaration is the local source of truth (Bicep is the one in Azure) and is rendered into
/// the emulator's <c>Config.json</c>.
/// </summary>
/// <remarks>
/// The names follow the messaging building block's <c>MessagingTopology</c>: the topic is the event's
/// <see cref="IntegrationEventDescriptor.MessageTypeName"/> (for example <c>carebridge.care-management.case-opened.v1</c>)
/// and the subscription is the consuming context's name. The AppHost cannot reference the messaging block (it would pull
/// Wolverine into the AppHost), so the convention is implemented twice and a test checks that the two agree.
/// </remarks>
public static class CareBridgeMessagingHostingExtensions
{
    /// <summary>The resource name of the Service Bus namespace, which is also the connection name the services use.</summary>
    public const string ServiceBusName = "messaging";

    private const int MaxResourceNameLength = 64;

    /// <summary>
    /// Adds the Service Bus namespace <see cref="ServiceBusName"/>, run as the emulator locally.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="useAzureSqlEdge">
    /// Use Azure SQL Edge as the emulator's SQL store. SQL Server 2022 is amd64-only and crashes under Docker Desktop's
    /// QEMU emulation on Apple Silicon (spike finding F-1); pass <see langword="true"/> on arm64 hosts.
    /// </param>
    /// <returns>The Service Bus resource builder.</returns>
    public static IResourceBuilder<AzureServiceBusResource> AddCareBridgeServiceBus(this IDistributedApplicationBuilder builder, bool useAzureSqlEdge)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddAzureServiceBus(ServiceBusName)
            .RunAsEmulator(emulator =>
            {
                if (useAzureSqlEdge)
                {
                    emulator.WithSqlServer(sql => sql.WithImageRegistry("mcr.microsoft.com").WithImage("azure-sql-edge", "latest"));
                }
            });
    }

    /// <summary>
    /// Declares the topic of <typeparamref name="TEvent"/> and one subscription per consuming context.
    /// <code>
    /// serviceBus.AddCareBridgeIntegrationEvent&lt;CaseOpened&gt;("monitoring", "coordination");
    /// </code>
    /// </summary>
    /// <typeparam name="TEvent">The integration event type, from the producing context's Contracts project.</typeparam>
    /// <param name="serviceBus">The Service Bus namespace.</param>
    /// <param name="consumingContexts">The names of the contexts that consume the event; at least one.</param>
    /// <returns>The topic resource builder.</returns>
    public static IResourceBuilder<AzureServiceBusTopicResource> AddCareBridgeIntegrationEvent<TEvent>(
        this IResourceBuilder<AzureServiceBusResource> serviceBus,
        params string[] consumingContexts)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(serviceBus);
        ArgumentNullException.ThrowIfNull(consumingContexts);

        return AddIntegrationEventTopic(serviceBus, typeof(TEvent), consumingContexts);
    }

    /// <summary>
    /// Declares the topic of <typeparamref name="TEvent"/> and one subscription per consuming context on the namespace of
    /// the AppHost's target (#116): the Azure resource, or the topology of a namespace outside the Helm chart.
    /// </summary>
    /// <typeparam name="TEvent">The integration event type, from the producing context's Contracts project.</typeparam>
    /// <param name="broker">The namespace.</param>
    /// <param name="consumingContexts">The names of the contexts that consume the event; at least one.</param>
    /// <returns>The same namespace.</returns>
    public static ICareBridgeMessageBroker AddCareBridgeIntegrationEvent<TEvent>(
        this ICareBridgeMessageBroker broker,
        params string[] consumingContexts)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(consumingContexts);

        broker.AddIntegrationEvent(typeof(TEvent), consumingContexts);
        return broker;
    }

    /// <summary>
    /// Adds the Service Bus namespace of the Kubernetes target (#116): a connection string resource
    /// <see cref="ServiceBusName"/>, whose value is the secret parameter <c>ConnectionStrings:messaging</c> (a value of the
    /// Helm chart). When the AppHost is published, the topology declared on it is written next to the chart as the Service
    /// Bus emulator's configuration, <see cref="CareBridgeExternalMessageBroker.EmulatorConfigFileName"/>.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <returns>The namespace.</returns>
    public static CareBridgeExternalMessageBroker AddCareBridgeExternalMessageBroker(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var broker = new CareBridgeExternalMessageBroker(builder.AddConnectionString(ServiceBusName));
        broker.AddPublishStep(builder);
        return broker;
    }

    /// <summary>Declares a topic and its subscriptions on the Azure resource.</summary>
    internal static IResourceBuilder<AzureServiceBusTopicResource> AddIntegrationEventTopic(
        IResourceBuilder<AzureServiceBusResource> serviceBus,
        Type eventType,
        IReadOnlyList<string> consumingContexts)
    {
        EnsureConsumers(eventType, consumingContexts);

        var topicName = TopicNameFor(eventType);
        var topicResourceName = ResourceNameFor(topicName["carebridge.".Length..]);
        var topic = serviceBus.AddServiceBusTopic(topicResourceName, topicName);

        foreach (var context in consumingContexts.Distinct(StringComparer.Ordinal))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(context, nameof(consumingContexts));
            topic.AddServiceBusSubscription(ResourceNameFor($"{topicResourceName}-{context}"), context);
        }

        return topic;
    }

    /// <summary>
    /// Throws unless the event has a consuming context. A topic without a subscription would drop every event, and the
    /// Service Bus emulator refuses to start with one ("At least one subscription required per topic"). Fails while the
    /// AppHost is being built.
    /// </summary>
    internal static void EnsureConsumers(Type eventType, IReadOnlyList<string> consumingContexts)
    {
        if (consumingContexts.Count == 0)
        {
            throw new ArgumentException(
                $"Integration event {eventType.Name} needs at least one consuming context: a topic without a subscription drops every event.",
                nameof(consumingContexts));
        }
    }

    /// <summary>
    /// Connects a context's API to the Service Bus namespace: it gets <c>ConnectionStrings:messaging</c> and starts only
    /// once the namespace (the emulator, locally) is ready.
    /// </summary>
    /// <remarks>
    /// Locally <c>ConnectionStrings:messaging</c> is the emulator's connection string. In Azure it is the namespace's
    /// endpoint and the API signs in with its managed identity (#60): Azure Service Bus Data Sender and Data Receiver on
    /// the namespace, instead of Aspire's default Data Owner. The API sends, receives and reads its dead-letter queues;
    /// it never creates or deletes topics and subscriptions, which the deployment's Bicep declares (the topology from
    /// <see cref="AddCareBridgeIntegrationEvent"/>), so it needs no Manage right.
    /// </remarks>
    /// <param name="context">The context's resources from <see cref="CareBridgeHostingExtensions.AddCareBridgeContext"/>.</param>
    /// <param name="serviceBus">The Service Bus namespace.</param>
    /// <returns>The same resources, for chaining.</returns>
    public static CareBridgeContextResources WithCareBridgeMessaging(
        this CareBridgeContextResources context,
        IResourceBuilder<AzureServiceBusResource> serviceBus)
    {
        ArgumentNullException.ThrowIfNull(serviceBus);
        return context.WithCareBridgeMessaging(new CareBridgeServiceBus(serviceBus));
    }

    /// <summary>
    /// Connects a context's API to the namespace of the AppHost's target (#116): <c>ConnectionStrings:messaging</c> and, in
    /// Azure, Azure Service Bus Data Sender and Data Receiver for its managed identity
    /// (see <see cref="WithCareBridgeMessaging(CareBridgeContextResources, IResourceBuilder{AzureServiceBusResource})"/>).
    /// </summary>
    /// <param name="context">The context's resources from <see cref="CareBridgeHostingExtensions.AddCareBridgeContext(IDistributedApplicationBuilder, string, string, string, ICareBridgeDatabaseServer)"/>.</param>
    /// <param name="broker">The namespace.</param>
    /// <returns>The same resources, for chaining.</returns>
    public static CareBridgeContextResources WithCareBridgeMessaging(
        this CareBridgeContextResources context,
        ICareBridgeMessageBroker broker)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(broker);

        broker.Connect(context.Api, ServiceBusBuiltInRole.AzureServiceBusDataSender, ServiceBusBuiltInRole.AzureServiceBusDataReceiver);
        return context;
    }

    /// <summary>Gets the topic name of an integration event type: its versioned message type name.</summary>
    /// <param name="eventType">The integration event type.</param>
    /// <returns>The topic name.</returns>
    public static string TopicNameFor(Type eventType) => IntegrationEventDescriptor.For(eventType).MessageTypeName;

    /// <summary>
    /// Turns a topic or subscription name into a valid Aspire resource name: letters, digits and single hyphens, at most
    /// 64 characters (longer names are shortened and given a stable hash suffix).
    /// </summary>
    private static string ResourceNameFor(string name)
    {
        var cleaned = new StringBuilder(name.Length);
        foreach (var character in name.ToLowerInvariant())
        {
            var next = char.IsAsciiLetterOrDigit(character) ? character : '-';
            if (next != '-' || (cleaned.Length > 0 && cleaned[^1] != '-'))
            {
                cleaned.Append(next);
            }
        }

        var result = cleaned.ToString().Trim('-');
        if (result.Length <= MaxResourceNameLength)
        {
            return result;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8];
        return $"{result[..(MaxResourceNameLength - hash.Length - 1)].TrimEnd('-')}-{hash}";
    }
}
