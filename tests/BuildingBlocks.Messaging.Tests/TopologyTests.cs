using Aspire.Hosting;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Testing;
using BuildingBlocks.Messaging.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.Hosting;
using Messaging.Sample.Consumer;
using Messaging.Sample.Contracts;
using Messaging.Sample.Producer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.AzureServiceBus;
using Wolverine.Runtime;
using Wolverine.Runtime.Routing;

namespace BuildingBlocks.Messaging.Tests;

/// <summary>
/// The topology declared in infrastructure-as-code (the AppHost) matches what the services route to and listen on
/// (ADR-016 risk 6). Services never create topics or subscriptions, so a mismatch would only show up at run time.
/// </summary>
public sealed class TopologyTests(ITestOutputHelper output)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AppHostTopology_MatchesWhatTheContextsDeclare()
    {
        var declared = await AppHostTopology.LoadAsync(CancellationToken);

        var producer = Registration(ProducerApp.Build([], NoInfrastructure(ProducerDbContext.ConnectionName)));
        var consumer = Registration(ConsumerApp.Build([], NoInfrastructure(ConsumerDbContext.ConnectionName)));
        var contexts = new[] { producer, consumer };

        foreach (var (topic, subscriptions) in declared.Topics)
        {
            output.WriteLine($"AppHost: topic {topic} -> subscriptions [{string.Join(", ", subscriptions)}]");
        }

        // Every published topic is declared, and every declared topic has a publisher.
        declared.Topics.Keys.Order(StringComparer.Ordinal).ShouldBe(contexts.SelectMany(context => context.Topics).Order(StringComparer.Ordinal));

        // Every subscription a context listens on is declared under its topic, and nothing else is.
        declared.Subscriptions.Order().ShouldBe(contexts.SelectMany(context => context.Subscriptions).Order());
    }

    [Fact]
    public void TopicAndSubscriptionNames_FollowTheConvention()
    {
        MessagingTopology.TopicFor<IntakeRegistered>().ShouldBe("carebridge.sample-producer.intake-registered.v1");
        MessagingTopology.TopicFor<IntakeFollowUpDue>().ShouldBe("carebridge.sample-producer.intake-follow-up-due.v1");
        MessagingTopology.SubscriptionFor(SampleContexts.Consumer).ShouldBe("sample-consumer");
        Should.Throw<ArgumentException>(() => MessagingTopology.SubscriptionFor("Sample_Consumer"));
        Should.Throw<ArgumentException>(() => MessagingTopology.SubscriptionFor(new string('a', 51)));
    }

    [Fact]
    public void IntegrationEvent_WithoutAConsumingContext_IsRejectedWhenTheAppHostIsBuilt()
    {
        // A topic without a subscription drops every event, and the Service Bus emulator refuses to start with one.
        var builder = DistributedApplication.CreateBuilder();
        var serviceBus = builder.AddAzureServiceBus("messaging");

        Should.Throw<ArgumentException>(() => serviceBus.AddCareBridgeIntegrationEvent<IntakeRegistered>())
            .ParamName.ShouldBe("consumingContexts");
    }

    [Fact]
    public async Task ContextApis_SendAndReceive_ButCannotManageTheNamespace()
    {
        // In Azure the APIs sign in with their managed identities (#60): Data Sender and Data Receiver instead of
        // Aspire's default Data Owner. Topics and subscriptions come from the deployment, so no API needs Manage.
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Messaging_Sample_AppHost>(CancellationToken);
        await using var _ = builder;
        var serviceBus = builder.Resources.OfType<AzureServiceBusResource>().Single();

        foreach (var context in new[] { SampleContexts.Producer, SampleContexts.Consumer })
        {
            var api = builder.Resources.Single(resource => resource.Name == context);
            var roles = api.Annotations.OfType<RoleAssignmentAnnotation>()
                .Where(annotation => annotation.Target == serviceBus)
                .SelectMany(annotation => annotation.Roles)
                .Select(role => role.Name)
                .Order(StringComparer.Ordinal)
                .ToArray();

            roles.ShouldBe(["AzureServiceBusDataReceiver", "AzureServiceBusDataSender"], customMessage: $"{api.Name} roles on {serviceBus.Name}");
        }
    }

    private static Action<WebApplicationBuilder> NoInfrastructure(string databaseConnectionName) => builder =>
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Never opened: the applications are built, not started.
            [$"ConnectionStrings:{databaseConnectionName}"] = "Host=localhost;Database=unused",
            ["ConnectionStrings:messaging"] = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true",
        });

    private static CareBridgeMessagingRegistration Registration(WebApplication app)
    {
        using (app)
        {
            return app.Services.GetRequiredService<CareBridgeMessagingRegistration>();
        }
    }
}

/// <summary>The same check against the running services: Wolverine's actual routes and listeners.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class RuntimeTopologyTests(MessagingFixture fixture, ITestOutputHelper output)
{
    [IntegrationFact]
    public async Task WolverineRoutesAndListeners_AreExactlyTheAppHostTopology()
    {
        var declared = await AppHostTopology.LoadAsync(TestContext.Current.CancellationToken);

        var producer = fixture.Producer.Services.GetRequiredService<IWolverineRuntime>();
        var routes = new[] { typeof(IntakeRegistered), typeof(IntakeFollowUpDue) }
            .SelectMany(type => producer.RoutingFor(type).Routes.OfType<MessageRoute>().Select(route => route.Uri))
            .ToList();
        var consumer = fixture.Consumer.Services.GetRequiredService<IWolverineRuntime>();
        var listeners = consumer.Endpoints.ActiveListeners()
            .Select(listener => listener.Uri)
            .Where(uri => uri.Scheme == "asb")
            .ToList();

        output.WriteLine($"Producer routes: {string.Join(", ", routes)}");
        output.WriteLine($"Consumer listeners: {string.Join(", ", listeners)}");

        routes.Select(uri => uri.ToString()).Order(StringComparer.Ordinal).ShouldBe(
            declared.Topics.Keys.Select(topic => AzureServiceBusEndpointUri.Topic(topic).ToString()).Order(StringComparer.Ordinal));
        listeners.Select(uri => uri.ToString()).Order(StringComparer.Ordinal).ShouldBe(
            declared.Subscriptions
                .Where(subscription => subscription.Subscription == SampleContexts.Consumer)
                .Select(subscription => AzureServiceBusEndpointUri.Subscription(subscription.Topic, subscription.Subscription).ToString())
                .Order(StringComparer.Ordinal));
    }
}

/// <summary>The topics and subscriptions the sample AppHost declares, read from its model without starting it.</summary>
/// <param name="Topics">Each topic name with its subscription names.</param>
internal sealed record AppHostTopology(IReadOnlyDictionary<string, string[]> Topics)
{
    public IEnumerable<(string Topic, string Subscription)> Subscriptions =>
        Topics.SelectMany(topic => topic.Value.Select(subscription => (topic.Key, subscription)));

    public static async Task<AppHostTopology> LoadAsync(CancellationToken cancellationToken)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Messaging_Sample_AppHost>(cancellationToken);
        await using var _ = builder;
        var subscriptions = builder.Resources.OfType<AzureServiceBusSubscriptionResource>().ToList();
        var topics = builder.Resources.OfType<AzureServiceBusTopicResource>().ToDictionary(
            topic => topic.TopicName,
            topic => subscriptions.Where(subscription => subscription.Parent == topic).Select(subscription => subscription.SubscriptionName).ToArray(),
            StringComparer.Ordinal);
        return new AppHostTopology(topics);
    }
}
