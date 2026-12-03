using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Migrator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace CareManagement.Integration.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the CareManagement integration tests: PostgreSQL 18 and the Service Bus emulator in
/// Testcontainers, a database migrated by the real migrator, and the real API on it, connected to the emulator.
/// </summary>
/// <remarks>
/// The emulator has the AppHost's topology for this context (#65): one topic per event care-management publishes and per
/// event it consumes, with care-management's subscription on the consumed ones. Every topic also has a test-only
/// <see cref="TapSubscription"/>, from which the tests read the exact messages on the wire (<see cref="ReadAsync{TEvent}"/>);
/// <see cref="SendAsync{TEvent}"/> puts an event on its topic as its producer would. The host's own milestone scheduler is
/// off; the tests run it with explicit instants.
/// </remarks>
public sealed class CareManagementIntegrationFixture : IAsyncLifetime
{
    /// <summary>The audience the context accepts, as the AppHost passes it.</summary>
    public const string Audience = "carebridge-care-management";

    /// <summary>The test-only subscription on every topic.</summary>
    public const string TapSubscription = "test-tap";

    /// <summary>The context's subscription name, as the API registers it.</summary>
    public const string ContextSubscription = "care-management";

    private static readonly Type[] PublishedEvents =
    [
        typeof(CareManagement.Contracts.CaseOpened),
        typeof(CareManagement.Contracts.CaseStatusChanged),
        typeof(CareManagement.Contracts.CarePlanActivated),
        typeof(CareManagement.Contracts.MilestoneCompleted),
        typeof(CareManagement.Contracts.MilestoneSkipped),
        typeof(CareManagement.Contracts.MilestoneMissed),
    ];

    private static readonly Type[] ConsumedEvents = [typeof(Coordination.Contracts.TaskCompleted), typeof(Coordination.Contracts.AppointmentCompleted)];

    private readonly PostgresFixture _postgres = new();
    private readonly CareManagementServiceBus _serviceBus = new();
    private readonly TestTokenIssuer _tokens = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ServiceBusReceivedMessage>> _tapped = new(StringComparer.Ordinal);
    private CareManagementApi? _api;

    /// <summary>Gets the API's database.</summary>
    public PostgresDatabase Database { get; private set; } = null!;

    /// <summary>Gets the running API's services.</summary>
    public IServiceProvider Services => Api.Services;

    /// <summary>Gets a Service Bus client for the emulator.</summary>
    public ServiceBusClient Broker => _serviceBus.Client;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CareManagementApi Api =>
        _api ?? throw new InvalidOperationException("The API is not running. Use the fixture only in [IntegrationFact] tests.");

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        await Task.WhenAll(_postgres.InitializeAsync().AsTask(), _serviceBus.InitializeAsync().AsTask());

        Database = await _postgres.CreateDatabaseAsync("api", CancellationToken);
        (await MigrateAsync(Database.ConnectionString, CancellationToken)).ShouldBe(0, "the migrator exits with 0");
        _api = new CareManagementApi(Database.ConnectionString, _serviceBus.ConnectionString, _tokens);
        _api.StartServer();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        await _serviceBus.DisposeAsync();
        await _postgres.DisposeAsync();
        _tokens.Dispose();
    }

    /// <summary>Creates an HTTP client for the running API.</summary>
    /// <returns>The client, without a token.</returns>
    public HttpClient CreateClient() => Api.CreateClient();

    /// <summary>Creates an HTTP client for the running API that calls it as <paramref name="persona"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <summary>
    /// Waits for the first message of <typeparamref name="TEvent"/> on its topic's tap whose payload matches, and returns
    /// it as the broker delivered it. Every tapped message is kept, so reading one event never loses another.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="match">Which event.</param>
    /// <param name="timeout">How long to wait; 30 seconds by default.</param>
    /// <returns>The message and its payload.</returns>
    public async Task<(ServiceBusReceivedMessage Message, TEvent Event)> ReadAsync<TEvent>(Func<TEvent, bool> match, TimeSpan? timeout = null)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(match);

        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (true)
        {
            foreach (var (message, payload) in Tapped<TEvent>())
            {
                if (match(payload))
                {
                    return (message, payload);
                }
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException($"No matching {typeof(TEvent).Name} on {MessagingTopology.TopicFor<TEvent>()}/{TapSubscription}.");
            }

            await DrainTapAsync<TEvent>(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// Reads the tap of <typeparamref name="TEvent"/> until it stays empty for <paramref name="quietPeriod"/>, then returns
    /// every tapped event that matches: for "exactly one" and "none" checks.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="match">Which events.</param>
    /// <param name="quietPeriod">How long the tap must stay empty.</param>
    /// <returns>The matching events, oldest first.</returns>
    public async Task<IReadOnlyList<TEvent>> ReadAllAsync<TEvent>(Func<TEvent, bool> match, TimeSpan quietPeriod)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(match);

        while (await DrainTapAsync<TEvent>(quietPeriod) > 0)
        {
            // Keep reading until the tap stays empty for the whole quiet period.
        }

        return [.. Tapped<TEvent>().Select(tapped => tapped.Event).Where(match)];
    }

    /// <summary>
    /// Puts an event on its topic as the producer's Wolverine host would: the versioned alias in <c>Subject</c>, the
    /// contract JSON as the body and a message id (the consumer's inbox key).
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="messageId">The message id; a new one by default.</param>
    /// <param name="traceParent">The W3C <c>traceparent</c> of the producer's span, in Wolverine's <c>parent-id</c> property.</param>
    /// <returns>The message id.</returns>
    public async Task<string> SendAsync<TEvent>(TEvent integrationEvent, string? messageId = null, string? traceParent = null)
        where TEvent : class, IIntegrationEvent
    {
        var message = new ServiceBusMessage(BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(integrationEvent, IntegrationEventJson.Options)))
        {
            MessageId = messageId ?? Guid.CreateVersion7().ToString(),
            Subject = IntegrationEventDescriptor.For<TEvent>().MessageTypeName,
            ContentType = "application/json",
        };
        if (traceParent is not null)
        {
            message.ApplicationProperties["parent-id"] = traceParent;
        }

        await using var sender = Broker.CreateSender(MessagingTopology.TopicFor<TEvent>());
        await sender.SendMessageAsync(message, CancellationToken);
        return message.MessageId;
    }

    /// <summary>Creates another empty database on the same server.</summary>
    /// <param name="prefix">The database name prefix.</param>
    /// <returns>The database.</returns>
    public Task<PostgresDatabase> CreateDatabaseAsync(string prefix) => _postgres.CreateDatabaseAsync(prefix, CancellationToken);

    /// <summary>
    /// Runs the real migration worker (CareManagement.Migrator) against a database: EF Core migrations, Wolverine's
    /// message store, then the seeders.
    /// </summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The migrator's exit code: 0 on success.</returns>
    public static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{CareManagementDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddCareManagementMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <summary>Runs a scalar query against a database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <returns>The value as a number.</returns>
    public static async Task<long> ScalarAsync(PostgresDatabase database, string sql, params (string Name, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(parameters);

        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }

    private List<(ServiceBusReceivedMessage Message, TEvent Event)> Tapped<TEvent>()
        where TEvent : class, IIntegrationEvent =>
        [
            .. _tapped.GetOrAdd(MessagingTopology.TopicFor<TEvent>(), _ => new())
                .Select(message => (message, JsonSerializer.Deserialize<TEvent>(message.Body.ToString(), IntegrationEventJson.Options)!)),
        ];

    private async Task<int> DrainTapAsync<TEvent>(TimeSpan wait)
        where TEvent : class, IIntegrationEvent
    {
        var topic = MessagingTopology.TopicFor<TEvent>();
        var buffer = _tapped.GetOrAdd(topic, _ => new());
        await using var receiver = Broker.CreateReceiver(topic, TapSubscription);
        var batch = await receiver.ReceiveMessagesAsync(50, wait, CancellationToken);
        foreach (var message in batch)
        {
            await receiver.CompleteMessageAsync(message, CancellationToken);
            buffer.Enqueue(message);
        }

        return batch.Count;
    }

    /// <summary>The emulator with care-management's topology and the test tap on every topic.</summary>
    private sealed class CareManagementServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig()
        {
            var config = new ServiceBusEmulatorConfig();
            foreach (var eventType in PublishedEvents)
            {
                config.WithTopic(MessagingTopology.TopicFor(eventType), TapSubscription);
            }

            foreach (var eventType in ConsumedEvents)
            {
                config.WithTopic(MessagingTopology.TopicFor(eventType), ContextSubscription, TapSubscription);
            }

            return config;
        }
    }

    /// <summary>The real API on the migrated database, connected to the emulator, trusting the test token issuer.</summary>
    private sealed class CareManagementApi(string databaseConnectionString, string brokerConnectionString, TestTokenIssuer tokens)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseCareBridgeTestTokens(tokens, Audience);
            builder.UseSetting($"ConnectionStrings:{CareManagementDbContext.ConnectionName}", databaseConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", brokerConnectionString);

            // One node per database: no leader election, so the durability agents start at once.
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");

            // The tests run the milestone scheduler themselves, with explicit instants.
            builder.UseSetting("CareManagement:MilestoneScheduler:Enabled", "false");
        }
    }
}

/// <summary>
/// The tests that share one <see cref="CareManagementIntegrationFixture"/>. One collection, so no two Wolverine hosts
/// start in parallel in one process, which Wolverine does not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CareManagementIntegrationTestGroup : ICollectionFixture<CareManagementIntegrationFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "CareManagement.Integration";
}
