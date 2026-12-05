using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Azure.Core;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Entra;
using CareBridge.BuildingBlocks.Messaging.DeadLetters;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using JasperFx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using OpenTelemetry.Metrics;
using Wolverine;
using Wolverine.AzureServiceBus;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.Runtime.Interop;
using Wolverine.Runtime.Serialization;

namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>Registers the messaging building block in a bounded context's API (ADR-016).</summary>
public static class CareBridgeMessagingExtensions
{
    /// <summary>
    /// Wires a bounded context to Azure Service Bus through Wolverine, with the transactional outbox and the durable
    /// inbox in the context's own PostgreSQL database:
    /// <code>
    /// builder.AddServiceDefaults();
    /// builder.AddCareBridgeMessaging&lt;MonitoringDbContext&gt;("monitoring", "monitoring-db", messaging => messaging
    ///     .Publish&lt;AlertRaised&gt;()
    ///     .Subscribe&lt;CaseOpened&gt;());
    /// </code>
    /// </summary>
    /// <remarks>
    /// <para>What it sets up (docs/developer/messaging.md):</para>
    /// <list type="bullet">
    /// <item><description>
    /// <b>The context's DbContext</b>, through <see cref="CareBridgeDataExtensions.AddCareBridgeDbContext{TContext}"/>
    /// with EF Core's retrying execution strategy turned off: Wolverine's transactional middleware opens an explicit
    /// transaction, which a retrying strategy refuses. Transient database failures in handlers are retried by the error
    /// policy instead. Do not call <c>AddCareBridgeDbContext</c> for the same context as well. The context must call
    /// <see cref="Storage.MessageStorageModelBuilderExtensions.MapCareBridgeMessageStorage"/> in <c>OnModelCreating</c>.
    /// </description></item>
    /// <item><description>
    /// <b>Outbox and inbox</b>: the PostgreSQL message store in the context's database (schema
    /// <see cref="CareBridgeMessagingOptions.Schema"/>), the EF Core transactional middleware on every handler, durable
    /// outboxes on every sender and durable inboxes on every listener, keyed by the message id. The tables are created by
    /// the migrator (<see cref="Storage.MessageStoreMigrationWorkerBuilderExtensions.AddMessageStore{TContext}"/>), never
    /// by the API.
    /// </description></item>
    /// <item><description>
    /// <b>The seam</b>: <see cref="IIntegrationEventPublisher"/> and <see cref="IUnitOfWork"/>, scoped.
    /// </description></item>
    /// <item><description>
    /// <b>Transport</b>: Service Bus from <c>ConnectionStrings:{BrokerConnectionName}</c>, one topic per published event
    /// and one subscription per consumed event (<see cref="MessagingTopology"/>). No auto-provisioning, no system
    /// queues, no resource setup at start-up: the topology belongs to the AppHost and Bicep.
    /// </description></item>
    /// <item><description>
    /// <b>Authentication</b> (#60): a connection string (the emulator) is used as it is. A namespace (what Aspire publishes
    /// for Azure) is reached with the host's <see cref="TokenCredential"/>, the app's managed identity, which needs only
    /// the Azure Service Bus Data Sender and Data Receiver roles. The message store in PostgreSQL signs in the same way
    /// as the context (<see cref="CareBridgeNpgsqlAuthentication"/>).
    /// </description></item>
    /// <item><description>
    /// <b>Wire format</b>: message type aliases <c>&lt;type&gt;.v&lt;version&gt;</c> from <c>[IntegrationEvent]</c>, never CLR
    /// names, and <see cref="IntegrationEventJson.Options"/> for the body.
    /// </description></item>
    /// <item><description>
    /// <b>Error policy</b>: non-transient failures are dead-lettered at once; any other exception is retried in-process
    /// with <see cref="CareBridgeMessagingOptions.RetryDelays"/> and then dead-lettered. Nothing is re-published to a
    /// topic.
    /// </description></item>
    /// <item><description>
    /// <b>Dead-letter visibility</b>: a monitor, a gauge and a health check (<see cref="DeadLetterMonitor"/>).
    /// </description></item>
    /// </list>
    /// </remarks>
    /// <typeparam name="TDbContext">The context's <see cref="DbContext"/>.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <param name="contextName">The bounded context name in kebab case; also its Service Bus subscription name.</param>
    /// <param name="databaseConnectionName">The connection name of the context's database, for example <c>monitoring-db</c>.</param>
    /// <param name="configure">Declares what the context publishes and consumes.</param>
    /// <returns>The same host builder, for chaining.</returns>
    public static IHostApplicationBuilder AddCareBridgeMessaging<TDbContext>(
        this IHostApplicationBuilder builder,
        string contextName,
        string databaseConnectionName,
        Action<CareBridgeMessagingBuilder>? configure = null)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseConnectionName);
        _ = MessagingTopology.SubscriptionFor(contextName);

        var messaging = new CareBridgeMessagingBuilder(contextName, typeof(TDbContext).Assembly);
        configure?.Invoke(messaging);

        var options = ReadOptions(builder.Configuration);
        var databaseConnectionString = builder.Configuration.GetCareBridgeConnectionString(databaseConnectionName);
        var broker = ReadBrokerConnection(builder, options);
        var registration = new CareBridgeMessagingRegistration(contextName, [.. messaging.Published], [.. messaging.Subscribed]);

        builder.AddCareBridgeDbContext<TDbContext>(databaseConnectionName, settings => settings.DisableRetry = true);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(registration);
        builder.Services.AddSingleton(broker);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddScoped<WolverineOutboxPublisher<TDbContext>>();
        builder.Services.AddScoped<IIntegrationEventPublisher>(services => services.GetRequiredService<WolverineOutboxPublisher<TDbContext>>());
        builder.Services.AddScoped<IUnitOfWork>(services => services.GetRequiredService<WolverineOutboxPublisher<TDbContext>>());

        if (CareBridgeNpgsqlAuthentication.UsesEntraAuthentication(databaseConnectionString))
        {
            // Azure: the message store gets its own data source that signs in with the managed identity. It is a
            // singleton, so the host disposes it.
            builder.Services.AddKeyedSingleton(
                MessageStoreDataSourceKey,
                (services, _) => CareBridgeNpgsqlAuthentication.CreateDataSource(databaseConnectionString, services.GetRequiredService<TokenCredential>));
        }

        builder.UseWolverine(wolverine => ConfigureWolverine(wolverine, messaging, options, databaseConnectionString, broker));

        builder.Services.AddSingleton<DeadLetterState>();
        builder.Services.AddHostedService<DeadLetterMonitor>();
        builder.Services.AddHealthChecks().AddCheck<DeadLetterHealthCheck>(DeadLetterHealthCheck.Name);
        builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(MessagingTelemetry.MeterName));

        return builder;
    }

    /// <summary>The service key of the message store's data source when it signs in with Microsoft Entra ID.</summary>
    internal const string MessageStoreDataSourceKey = "CareBridge.Messaging.MessageStore";

    /// <summary>
    /// Reads <c>ConnectionStrings:{BrokerConnectionName}</c>: a connection string as it is, a namespace with the host's
    /// credential (<see cref="BrokerConnection"/>).
    /// </summary>
    internal static BrokerConnection ReadBrokerConnection(IHostApplicationBuilder builder, CareBridgeMessagingOptions options)
    {
        var value = builder.Configuration.GetConnectionString(options.BrokerConnectionName);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"The Service Bus connection string 'ConnectionStrings:{options.BrokerConnectionName}' is missing. "
                + "Reference the Service Bus resource from the AppHost or set it in configuration.");
        }

        return BrokerConnection.IsNamespace(value)
            ? BrokerConnection.FromNamespace(value, builder.GetOrAddCareBridgeAzureCredential())
            : BrokerConnection.FromConnectionString(value);
    }

    /// <summary>Copies the integration event wire format (<see cref="IntegrationEventJson.Options"/>) into Wolverine's serializer options.</summary>
    /// <param name="target">Wolverine's System.Text.Json options.</param>
    internal static void ApplyWireFormat(JsonSerializerOptions target)
    {
        var source = IntegrationEventJson.Options;
        target.PropertyNamingPolicy = source.PropertyNamingPolicy;
        target.PropertyNameCaseInsensitive = source.PropertyNameCaseInsensitive;
        target.DictionaryKeyPolicy = source.DictionaryKeyPolicy;
        target.NumberHandling = source.NumberHandling;
        target.RespectNullableAnnotations = source.RespectNullableAnnotations;
        target.RespectRequiredConstructorParameters = source.RespectRequiredConstructorParameters;
        target.TypeInfoResolver = new DefaultJsonTypeInfoResolver();
        target.Converters.Clear();
        foreach (var converter in source.Converters)
        {
            target.Converters.Add(converter);
        }
    }

    internal static CareBridgeMessagingOptions ReadOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(CareBridgeMessagingOptions.SectionName);
        var options = section.Get<CareBridgeMessagingOptions>() ?? new CareBridgeMessagingOptions();

        // The binder appends configured list items to the defaults; configured retry delays replace them instead.
        var retryDelays = section.GetSection(nameof(CareBridgeMessagingOptions.RetryDelays));
        if (retryDelays.Exists())
        {
            options.RetryDelays = retryDelays.Get<TimeSpan[]>() ?? [];
        }

        if (options.RetryDelays.Any(delay => delay <= TimeSpan.Zero))
        {
            throw new InvalidOperationException($"{CareBridgeMessagingOptions.SectionName}:RetryDelays must all be positive.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.DeadLetterPollInterval, TimeSpan.Zero, "Messaging:DeadLetterPollInterval");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.InboxRetention, TimeSpan.Zero, "Messaging:InboxRetention");
        return options;
    }

    private static void ConfigureWolverine(
        WolverineOptions wolverine,
        CareBridgeMessagingBuilder messaging,
        CareBridgeMessagingOptions options,
        string databaseConnectionString,
        BrokerConnection broker)
    {
        wolverine.ServiceName = messaging.ContextName;
        wolverine.ApplicationAssembly = messaging.HandlerAssembly;
        wolverine.CodeGeneration.TypeLoadMode = options.CodeGeneration;

        // Wire format: the body is the event, serialized exactly as the contract tests export its schema.
        wolverine.UseSystemTextJsonForSerialization(ApplyWireFormat);

        // Outbox and inbox in the context's own database, in one transaction with the business data.
        if (CareBridgeNpgsqlAuthentication.UsesEntraAuthentication(databaseConnectionString))
        {
            wolverine.PersistMessagesWithPostgresqlUsingDataSourceFromContainer(
                services => services.GetRequiredKeyedService<NpgsqlDataSource>(MessageStoreDataSourceKey),
                options.Schema);
        }
        else
        {
            wolverine.PersistMessagesWithPostgresql(databaseConnectionString, options.Schema);
        }

        wolverine.UseEntityFrameworkCoreTransactions();
        wolverine.Policies.AutoApplyTransactions();
        wolverine.Policies.UseDurableInboxOnAllListeners();
        wolverine.Policies.UseDurableOutboxOnAllSendingEndpoints();
        wolverine.Durability.Mode = options.Durability;
        wolverine.Durability.MessageIdentity = MessageIdentity.IdOnly;
        wolverine.Durability.KeepAfterMessageHandling = options.InboxRetention;

        // The migrator creates the tables (AddMessageStore); the API never changes the schema at run time.
        wolverine.AutoBuildMessageStorageOnStartup = AutoCreate.None;

        // Transport. No AutoProvision(), no AddResourceSetupOnStartup() and no system queues: the topology is declared
        // in infrastructure-as-code, so services need only the Data Sender/Receiver roles (ADR-016 §2, spike F-4).
        // Without the retry queue, a Requeue() or a native scheduled retry from a subscription would re-publish the copy
        // to the topic (spike F-6), so Wolverine logs a warning per subscription listener at start-up. The error policy
        // below never requeues; AssertSubscriptionRequeuesDoNotFanOut() is not used because in Wolverine 6.67 it refuses
        // any subscription listener without system queues, whatever the policy (docs/developer/messaging.md).
        var transport = broker.UsesCredential
            ? wolverine.UseAzureServiceBus(broker.FullyQualifiedNamespace!, broker.Credential!, client => BrokerConnection.Configure(client, options))
            : wolverine.UseAzureServiceBus(broker.ConnectionString!, client => BrokerConnection.Configure(client, options));
        transport.SystemQueuesAreEnabled(false);

        // One place for every dead letter (#92): a message the broker dead-letters natively (MaxDeliveryCount, TTL) is
        // drained from its subscription's $DeadLetterQueue into wolverine_dead_letters, next to the handler failures, so
        // the dead-letter tool lists and replays both alike and a replay reaches this context only. The drain reads over
        // the transport's own client: no extra AMQP connection.
        transport.EnableDeadLetterQueueRecovery();

        // A message type nobody handles here is a contract problem, not something to drop silently.
        wolverine.UnknownMessageBehavior = UnknownMessageBehavior.DeadLetterQueue;

        // The versioned alias from [IntegrationEvent], never the CLR name (ADR-016 risk 7, spike F-10): the naming
        // strategy sets it on outgoing envelopes, the registration maps it back to the type on incoming ones.
        IntegrationEventMessageNaming.EnsureRegistered();
        foreach (var eventType in messaging.Published.Concat(messaging.Subscribed).Distinct())
        {
            wolverine.RegisterMessageType(eventType, IntegrationEventDescriptor.For(eventType).MessageTypeName);
        }

        // Every outgoing envelope of a published event carries the CloudEvents attributes, also when a handler cascades
        // the event (returns it, or sends it through IMessageBus) instead of staging it with IIntegrationEventPublisher.
        foreach (var eventType in messaging.Published)
        {
            var descriptor = IntegrationEventDescriptor.For(eventType);
            wolverine.PublishMessage(eventType)
                .ToAzureServiceBusTopic(MessagingTopology.TopicFor(eventType))
                .CustomizeOutgoing(envelope => CloudEventProperties.Apply(envelope.Headers, descriptor, TimeProvider.System.GetUtcNow()));
        }

        var subscription = MessagingTopology.SubscriptionFor(messaging.ContextName);
        foreach (var eventType in messaging.Subscribed)
        {
            wolverine.ListenToAzureServiceBusSubscription(subscription).FromTopic(MessagingTopology.TopicFor(eventType));
        }

        // Error policy (ADR-016 §3). Non-transient: dead-letter at once. Everything else: in-process exponential
        // back-off, then dead-letter. Never requeue forever (v0.6 F3) and never re-publish to a topic (spike F-6).
        wolverine.OnException<NonTransientMessageException>()
            .Or<JsonException>()
            .Or<WolverineSerializationException>()
            .Or<InvalidEnvelopeException>()
            .Or<UnknownMessageTypeNameException>()
            .MoveToErrorQueue();
        if (options.RetryDelays.Count == 0)
        {
            wolverine.OnAnyException().MoveToErrorQueue();
        }
        else
        {
            wolverine.OnAnyException()
                .RetryWithCooldown([.. options.RetryDelays])
                .Then.MoveToErrorQueue();
        }

        foreach (var customize in messaging.WolverineCustomizations)
        {
            customize(wolverine);
        }
    }
}
