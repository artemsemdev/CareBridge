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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Contracts;
using Monitoring.Migrator;
using Npgsql;
using MilestoneMissed = CareManagement.Contracts.MilestoneMissed;

namespace Monitoring.Integration.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the Monitoring integration tests: PostgreSQL 18 and the Service Bus emulator in
/// Testcontainers, a database migrated by the real migrator, and the real API on it, publishing to the emulator.
/// </summary>
/// <remarks>
/// Every topic the context publishes to has a test-only <see cref="TapSubscription"/>, from which tests read the exact
/// message the API put on the wire. The topic of care-management's <see cref="MilestoneMissed"/>, which the context
/// consumes (#71), has the context's <see cref="ContextSubscription"/> as the AppHost declares it, and
/// <see cref="SendAsync{TEvent}"/> puts an event on it as care-management's host would. Declare a topic for each new
/// event in <see cref="MonitoringServiceBus"/>.
/// </remarks>
public sealed class MonitoringIntegrationFixture : IAsyncLifetime
{
    /// <summary>The test-only subscription on every topic.</summary>
    public const string TapSubscription = "test-tap";

    /// <summary>The context's subscription on the topics it consumes, as the API listens on it and the AppHost declares it.</summary>
    public const string ContextSubscription = "monitoring";

    /// <summary>The audience the context accepts, as the AppHost passes it.</summary>
    public const string Audience = "carebridge-monitoring";

    private readonly PostgresFixture _postgres = new();
    private readonly MonitoringServiceBus _serviceBus = new();
    private readonly TestTokenIssuer _tokens = new();
    private MonitoringApi? _api;

    /// <summary>Gets the topic of <see cref="ObservationRecorded"/>.</summary>
    public static string ObservationRecordedTopic => MessagingTopology.TopicFor<ObservationRecorded>();

    /// <summary>Gets the topic of <see cref="AlertRaised"/>.</summary>
    public static string AlertRaisedTopic => MessagingTopology.TopicFor<AlertRaised>();

    /// <summary>Gets the topic of <see cref="AlertAcknowledged"/>.</summary>
    public static string AlertAcknowledgedTopic => MessagingTopology.TopicFor<AlertAcknowledged>();

    /// <summary>Gets the topic of <see cref="AlertResolved"/>.</summary>
    public static string AlertResolvedTopic => MessagingTopology.TopicFor<AlertResolved>();

    /// <summary>Gets the topic of <see cref="AlertEscalated"/>.</summary>
    public static string AlertEscalatedTopic => MessagingTopology.TopicFor<AlertEscalated>();

    /// <summary>Gets the topic of care-management's <see cref="MilestoneMissed"/>, which the context consumes.</summary>
    public static string MilestoneMissedTopic => MessagingTopology.TopicFor<MilestoneMissed>();

    /// <summary>
    /// Gets the acknowledgement SLA of Critical alerts in these tests: a few seconds instead of 15 minutes, so the
    /// scheduled escalation runs on the real durable queue within a test's bounded wait.
    /// </summary>
    public static TimeSpan CriticalAcknowledgementSla { get; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets the API's database.</summary>
    public PostgresDatabase Database { get; private set; } = null!;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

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
        _api = new MonitoringApi(Database.ConnectionString, _serviceBus.ConnectionString, _tokens);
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

    /// <summary>Creates an anonymous HTTP client for the running API, for the health probes.</summary>
    /// <returns>The client.</returns>
    public HttpClient CreateClient() =>
        (_api ?? throw new InvalidOperationException("The API is not running. Use the fixture only in [IntegrationFact] tests.")).CreateClient();

    /// <summary>Creates an HTTP client for the running API that calls it as <paramref name="persona"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <summary>Creates another empty database on the same server.</summary>
    /// <param name="prefix">The database name prefix.</param>
    /// <returns>The database.</returns>
    public Task<PostgresDatabase> CreateDatabaseAsync(string prefix) => _postgres.CreateDatabaseAsync(prefix, CancellationToken);

    /// <summary>
    /// Runs the real migration worker (Monitoring.Migrator) against a database: EF Core migrations, Wolverine's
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
            [$"ConnectionStrings:{MonitoringDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddMonitoringMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <summary>Runs a scalar query against a database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query.</param>
    /// <returns>The value as a number.</returns>
    public static async Task<long> ScalarAsync(PostgresDatabase database, string sql)
    {
        ArgumentNullException.ThrowIfNull(database);

        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads (and completes) messages from the <see cref="TapSubscription"/> of a topic until one mentions
    /// <paramref name="id"/>.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="id">An identifier in the message body.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>The message as the broker delivered it.</returns>
    public async Task<ServiceBusReceivedMessage> ReadTapAsync(string topic, Guid id, TimeSpan timeout)
    {
        await using var receiver = _serviceBus.Client.CreateReceiver(topic, TapSubscription);
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var batch = await receiver.ReceiveMessagesAsync(20, TimeSpan.FromSeconds(2), CancellationToken);
            ServiceBusReceivedMessage? found = null;
            foreach (var message in batch)
            {
                await receiver.CompleteMessageAsync(message, CancellationToken);
                if (found is null && message.Body.ToString().Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    found = message;
                }
            }

            if (found is not null)
            {
                return found;
            }
        }

        throw new TimeoutException($"No message for {id} on {topic}/{TapSubscription}.");
    }

    /// <summary>
    /// Puts an event on its topic as the producer's Wolverine host would: the versioned alias in <c>Subject</c>, the
    /// contract JSON as the body and a message id (the consumer's inbox key).
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="messageId">The message id; a new one by default.</param>
    /// <returns>The message id.</returns>
    public Task<Guid> SendAsync<TEvent>(TEvent integrationEvent, Guid? messageId = null)
        where TEvent : class, IIntegrationEvent =>
        SendJsonAsync<TEvent>(JsonSerializer.Serialize(integrationEvent, IntegrationEventJson.Options), messageId);

    /// <summary>
    /// Puts a JSON body on the topic of <typeparamref name="TEvent"/>, with the producer's <c>Subject</c>: for a body
    /// written by hand from the event's committed JSON Schema (the consumer's side of the contract).
    /// </summary>
    /// <typeparam name="TEvent">The event type the body claims to be.</typeparam>
    /// <param name="json">The body.</param>
    /// <param name="messageId">The message id; a new one by default.</param>
    /// <returns>The message id.</returns>
    public async Task<Guid> SendJsonAsync<TEvent>(string json, Guid? messageId = null)
        where TEvent : class, IIntegrationEvent
    {
        var id = messageId ?? Guid.CreateVersion7();
        var message = new ServiceBusMessage(BinaryData.FromString(json))
        {
            MessageId = id.ToString(),
            Subject = IntegrationEventDescriptor.For<TEvent>().MessageTypeName,
            ContentType = "application/json",
        };

        await using var sender = _serviceBus.Client.CreateSender(MessagingTopology.TopicFor<TEvent>());
        await sender.SendMessageAsync(message, CancellationToken);
        return id;
    }

    /// <summary>
    /// Reads (and completes) the messages of a topic's <see cref="TapSubscription"/> until it stays empty for
    /// <paramref name="quietPeriod"/>, and counts the ones that mention <paramref name="id"/>: for "exactly one" checks.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="id">An identifier in the message body.</param>
    /// <param name="quietPeriod">How long the tap must stay empty.</param>
    /// <returns>The number of messages that mention the id.</returns>
    public async Task<int> CountTapAsync(string topic, Guid id, TimeSpan quietPeriod)
    {
        await using var receiver = _serviceBus.Client.CreateReceiver(topic, TapSubscription);
        var count = 0;
        while (true)
        {
            var batch = await receiver.ReceiveMessagesAsync(50, quietPeriod, CancellationToken);
            if (batch.Count == 0)
            {
                return count;
            }

            foreach (var message in batch)
            {
                await receiver.CompleteMessageAsync(message, CancellationToken);
                if (message.Body.ToString().Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }
        }
    }

    /// <summary>The real API on the migrated database, publishing to the emulator, trusting the test token issuer.</summary>
    private sealed class MonitoringApi(string databaseConnectionString, string brokerConnectionString, TestTokenIssuer tokens)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseCareBridgeTestTokens(tokens, Audience);
            builder.UseSetting($"ConnectionStrings:{MonitoringDbContext.ConnectionName}", databaseConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", brokerConnectionString);

            // One node per database: no leader election, so the durability agents start at once.
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
            builder.UseSetting("Monitoring:Alerts:CriticalAcknowledgementSla", CriticalAcknowledgementSla.ToString("c", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The emulator with the context's topics, each with the test tap.</summary>
    private sealed class MonitoringServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig() =>
            new ServiceBusEmulatorConfig()
                .WithTopic(ObservationRecordedTopic, TapSubscription)
                .WithTopic(AlertRaisedTopic, TapSubscription)
                .WithTopic(AlertAcknowledgedTopic, TapSubscription)
                .WithTopic(AlertResolvedTopic, TapSubscription)
                .WithTopic(AlertEscalatedTopic, TapSubscription)
                .WithTopic(MilestoneMissedTopic, ContextSubscription, TapSubscription);
    }
}

/// <summary>
/// The tests that share one <see cref="MonitoringIntegrationFixture"/>. One collection, so no two Wolverine hosts
/// start in parallel in one process, which Wolverine does not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class MonitoringIntegrationTestGroup : ICollectionFixture<MonitoringIntegrationFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Monitoring.Integration";
}
