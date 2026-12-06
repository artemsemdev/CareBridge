using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Pipelines;
using Azure.Provisioning.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.Hosting;

/// <summary>
/// The Service Bus namespace the contexts and the BFF exchange integration events through (ADR-016), in the form of the
/// AppHost's target: <see cref="CareBridgeServiceBus"/> (the emulator in run mode, a namespace in Azure) or
/// <see cref="CareBridgeExternalMessageBroker"/> (a namespace outside the Helm chart, for the Kubernetes target, #116).
/// Either way the topology is declared here, one topic per integration event version and one subscription per consuming
/// context (<see cref="CareBridgeMessagingHostingExtensions.AddCareBridgeIntegrationEvent{TEvent}(ICareBridgeMessageBroker, string[])"/>).
/// </summary>
public interface ICareBridgeMessageBroker
{
    /// <summary>Declares the topic of an integration event and one subscription per consuming context.</summary>
    /// <param name="eventType">The integration event type.</param>
    /// <param name="consumingContexts">The names of the contexts that consume it; at least one.</param>
    void AddIntegrationEvent(Type eventType, IReadOnlyList<string> consumingContexts);

    /// <summary>
    /// Gives an app <c>ConnectionStrings:messaging</c> once and, in Azure, the given Service Bus roles on the namespace
    /// (managed identity, #60).
    /// </summary>
    /// <typeparam name="TResource">The app's resource type.</typeparam>
    /// <param name="app">A context API or the BFF.</param>
    /// <param name="roles">The roles its identity needs in Azure.</param>
    /// <returns>The app.</returns>
    IResourceBuilder<TResource> Connect<TResource>(IResourceBuilder<TResource> app, params ServiceBusBuiltInRole[] roles)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport;
}

/// <summary>
/// The namespace added with <c>AddAzureServiceBus("messaging")</c>: the Service Bus emulator when the AppHost runs, a
/// namespace when it is published to Azure.
/// </summary>
/// <param name="ServiceBus">The Azure resource.</param>
public sealed record CareBridgeServiceBus(IResourceBuilder<AzureServiceBusResource> ServiceBus) : ICareBridgeMessageBroker
{
    /// <inheritdoc />
    public void AddIntegrationEvent(Type eventType, IReadOnlyList<string> consumingContexts) =>
        CareBridgeMessagingHostingExtensions.AddIntegrationEventTopic(ServiceBus, eventType, consumingContexts);

    /// <inheritdoc />
    public IResourceBuilder<TResource> Connect<TResource>(IResourceBuilder<TResource> app, params ServiceBusBuiltInRole[] roles)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(roles);

        var referenced = app.Resource.Annotations.OfType<ResourceRelationshipAnnotation>()
            .Any(relationship => relationship.Resource == ServiceBus.Resource && relationship.Type == "Reference");
        if (!referenced)
        {
            app.WithReference(ServiceBus).WaitFor(ServiceBus);
        }

        return roles.Length == 0 ? app : app.WithRoleAssignments(ServiceBus, roles);
    }
}

/// <summary>
/// A Service Bus namespace that is not part of the application (#116): the Kubernetes target's Helm chart connects to it
/// with the connection string in the secret value <c>ConnectionStrings:messaging</c>. On kind the CI job runs the Service
/// Bus emulator with the topology this AppHost declares, which <c>aspire publish</c> writes next to the chart as
/// <see cref="EmulatorConfigFileName"/>; on AKS it would be the Azure namespace that infra/azure declares, with managed
/// identities instead of a connection string (docs/deployment/kubernetes.md).
/// </summary>
public sealed class CareBridgeExternalMessageBroker : ICareBridgeMessageBroker
{
    /// <summary>The file the topology is written to, in the publish output: the Service Bus emulator's <c>Config.json</c>.</summary>
    public const string EmulatorConfigFileName = "servicebus-emulator-config.json";

    /// <summary>The namespace name in the emulator's configuration, the one its documentation uses.</summary>
    public const string EmulatorNamespaceName = "sbemulatorns";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, NewLine = "\n" };

    private readonly List<(string Topic, List<string> Subscriptions)> _topics = [];

    /// <summary>Initializes a new instance of the <see cref="CareBridgeExternalMessageBroker"/> class.</summary>
    /// <param name="connection">The connection string resource <c>messaging</c>.</param>
    public CareBridgeExternalMessageBroker(IResourceBuilder<IResourceWithConnectionString> connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Connection = connection;
    }

    /// <summary>Gets the connection string resource, <c>messaging</c>.</summary>
    public IResourceBuilder<IResourceWithConnectionString> Connection { get; }

    /// <summary>Gets the declared topics with their subscriptions, in declaration order.</summary>
    public IReadOnlyList<(string Topic, IReadOnlyList<string> Subscriptions)> Topics =>
        [.. _topics.Select(topic => (topic.Topic, (IReadOnlyList<string>)topic.Subscriptions))];

    /// <inheritdoc />
    public void AddIntegrationEvent(Type eventType, IReadOnlyList<string> consumingContexts)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(consumingContexts);
        CareBridgeMessagingHostingExtensions.EnsureConsumers(eventType, consumingContexts);

        var subscriptions = new List<string>();
        foreach (var context in consumingContexts.Distinct(StringComparer.Ordinal))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(context, nameof(consumingContexts));
            subscriptions.Add(context);
        }

        _topics.Add((CareBridgeMessagingHostingExtensions.TopicNameFor(eventType), subscriptions));
    }

    /// <inheritdoc />
    public IResourceBuilder<TResource> Connect<TResource>(IResourceBuilder<TResource> app, params ServiceBusBuiltInRole[] roles)
        where TResource : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(app);

        var referenced = app.Resource.Annotations.OfType<ResourceRelationshipAnnotation>()
            .Any(relationship => relationship.Resource == Connection.Resource && relationship.Type == "Reference");
        return referenced ? app : app.WithReference(Connection);
    }

    /// <summary>
    /// Renders the topology as the Service Bus emulator's <c>Config.json</c>: every topic with its subscriptions, without
    /// filter rules and with the emulator's default properties, as Aspire writes it for the emulator in run mode.
    /// </summary>
    /// <returns>The JSON, ending with a newline.</returns>
    public string ToEmulatorConfig()
    {
        var document = new
        {
            UserConfig = new
            {
                Namespaces = new[]
                {
                    new
                    {
                        Name = EmulatorNamespaceName,
                        Queues = Array.Empty<object>(),
                        Topics = _topics.Select(topic => new
                        {
                            Name = topic.Topic,
                            Properties = new { },
                            Subscriptions = topic.Subscriptions.Select(subscription => new
                            {
                                Name = subscription,
                                Properties = new { },
                                Rules = Array.Empty<object>(),
                            }),
                        }),
                    },
                },
                Logging = new { Type = "File" },
            },
        };

        return JsonSerializer.Serialize(document, WriteOptions) + "\n";
    }

    /// <summary>
    /// Writes <see cref="EmulatorConfigFileName"/> into the publish output when the AppHost is published, as a step of the
    /// publish pipeline. <c>aspire run</c> never runs it.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    internal void AddPublishStep(IDistributedApplicationBuilder builder) =>
        builder.Pipeline.AddStep(
            "write-servicebus-emulator-config",
            async context =>
            {
                var output = context.Services.GetRequiredService<IPipelineOutputService>().GetOutputDirectory();
                Directory.CreateDirectory(output);
                await File.WriteAllTextAsync(Path.Combine(output, EmulatorConfigFileName), ToEmulatorConfig(), context.CancellationToken)
                    .ConfigureAwait(false);
            },
            requiredBy: WellKnownPipelineSteps.Publish);
}
