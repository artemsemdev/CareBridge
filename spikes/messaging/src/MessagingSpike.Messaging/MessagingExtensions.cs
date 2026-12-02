using Azure.Messaging.ServiceBus;
using JasperFx;
using MessagingSpike.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.AzureServiceBus;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;

namespace MessagingSpike.Messaging;

/// <summary>Thrown by handlers for failures that retrying cannot fix (bad data, contract violation).</summary>
public sealed class NonTransientMessageException(string message) : Exception(message);

/// <summary>
/// One call per service wires the whole messaging stack the same way. This is the prototype of the
/// M1 messaging building block (#39).
/// </summary>
public static class MessagingExtensions
{
    /// <summary>Wolverine's <see cref="System.Diagnostics.ActivitySource"/> name, for OpenTelemetry.</summary>
    public const string WolverineActivitySource = "Wolverine";

    public static WebApplicationBuilder AddIntegrationMessaging<TDbContext>(
        this WebApplicationBuilder builder,
        string contextName,
        string databaseConnectionName,
        Action<DbContextOptionsBuilder, string> configureDbContext,
        Action<WolverineOptions> configureRouting,
        string businessSchemaDdl)
        where TDbContext : DbContext
    {
        var config = builder.Configuration;
        var dbConnectionString = config.GetConnectionString(databaseConnectionName)
            ?? throw new InvalidOperationException($"Missing connection string '{databaseConnectionName}'.");
        var brokerConnectionString = config.GetConnectionString("messaging")
            ?? throw new InvalidOperationException("Missing connection string 'messaging' (Azure Service Bus).");
        var settings = config.GetSection("Messaging").Get<MessagingSettings>() ?? new MessagingSettings();

        // EF Core DbContext with Wolverine's envelope tables mapped into the model, so outbox rows are
        // written by the same SaveChanges/transaction as the business rows.
        builder.Services.AddDbContextWithWolverineIntegration<TDbContext>(
            options => configureDbContext(options, dbConnectionString));

        // Registered before UseWolverine so it runs first. See README finding F-3 (EF Core 11 vs Weasel).
        builder.Services.AddHostedService(_ => new SchemaInitializer(dbConnectionString, businessSchemaDdl));

        builder.Services.AddScoped<WolverineOutboxPublisher<TDbContext>>();
        builder.Services.AddScoped<IIntegrationEventPublisher>(sp => sp.GetRequiredService<WolverineOutboxPublisher<TDbContext>>());
        builder.Services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<WolverineOutboxPublisher<TDbContext>>());

        builder.Host.UseWolverine(opts =>
        {
            opts.ServiceName = contextName;
            opts.ApplicationAssembly = typeof(TDbContext).Assembly;

            // --- Durability: outbox + inbox in the context's own PostgreSQL database -------------
            opts.PersistMessagesWithPostgresql(dbConnectionString, "wolverine");
            opts.UseEntityFrameworkCoreTransactions();
            opts.Policies.AutoApplyTransactions();
            opts.Policies.UseDurableInboxOnAllListeners();
            opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
            opts.Durability.Mode = settings.SingleNode ? DurabilityMode.Solo : DurabilityMode.Balanced;
            opts.Durability.KeepAfterMessageHandling = TimeSpan.FromMinutes(settings.InboxRetentionMinutes);
            opts.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;
            // No AddResourceSetupOnStartup(): it would also try to provision the broker topology
            // through the Service Bus administration API (see README finding F-4).

            // --- Transport: Azure Service Bus (emulator locally, connection string from Aspire) --
            // Topology (topics/subscriptions) is owned by infrastructure-as-code (AppHost / Bicep),
            // so services need only Data Sender/Receiver rights: no AutoProvision, no system queues.
            opts.UseAzureServiceBus(brokerConnectionString, client =>
                {
                    client.RetryOptions.MaxRetries = settings.BrokerMaxRetries;
                    client.RetryOptions.TryTimeout = TimeSpan.FromSeconds(settings.BrokerTryTimeoutSeconds);
                    client.TransportType = ServiceBusTransportType.AmqpTcp;
                })
                .SystemQueuesAreEnabled(false);

            // --- Error policy -------------------------------------------------------------------
            // Non-transient: dead-letter immediately. Everything else: exponential back-off, then
            // dead-letter. No infinite requeue (fixes v0.6 finding F3).
            opts.OnException<NonTransientMessageException>().MoveToErrorQueue();
            opts.OnAnyException()
                .RetryWithCooldown(settings.RetryDelays())
                .Then.MoveToErrorQueue();

            configureRouting(opts);
        });

        return builder;
    }

    /// <summary>Convention: integration event <typeparamref name="TEvent"/> goes to its own topic.</summary>
    public static void PublishIntegrationEvent<TEvent>(this WolverineOptions opts) where TEvent : IIntegrationEvent
        => opts.PublishMessage<TEvent>().ToAzureServiceBusTopic(Topology.TopicFor<TEvent>());

    /// <summary>Convention: the consuming context listens on its own subscription of the event's topic.</summary>
    public static void SubscribeToIntegrationEvent<TEvent>(this WolverineOptions opts, string consumingContext)
        where TEvent : IIntegrationEvent
        => opts.ListenToAzureServiceBusSubscription(Topology.SubscriptionFor(consumingContext))
            .FromTopic(Topology.TopicFor<TEvent>());
}

public sealed class MessagingSettings
{
    /// <summary>Solo durability mode: one node owns all envelopes (local dev and tests).</summary>
    public bool SingleNode { get; set; }

    /// <summary>In-process exponential back-off (comma-separated milliseconds) before a message is dead-lettered.</summary>
    public string RetryDelaysMs { get; set; } = "200,1000,5000";

    public TimeSpan[] RetryDelays() =>
        RetryDelaysMs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ms => TimeSpan.FromMilliseconds(int.Parse(ms, System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();

    /// <summary>How long handled message ids stay in the inbox for de-duplication.</summary>
    public int InboxRetentionMinutes { get; set; } = 60 * 24;

    public int BrokerMaxRetries { get; set; } = 3;

    public int BrokerTryTimeoutSeconds { get; set; } = 60;
}
