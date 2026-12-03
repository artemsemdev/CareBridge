using System.Globalization;
using System.Net.Http.Headers;
using Azure.Messaging.ServiceBus;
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

namespace Monitoring.Integration.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the Monitoring integration tests: PostgreSQL 18 and the Service Bus emulator in
/// Testcontainers, a database migrated by the real migrator, and the real API on it, publishing to the emulator.
/// </summary>
/// <remarks>
/// Every topic the context publishes to has a test-only <see cref="TapSubscription"/>, from which tests read the exact
/// message the API put on the wire. Declare a topic for each new event in <see cref="MonitoringServiceBus"/>.
/// </remarks>
public sealed class MonitoringIntegrationFixture : IAsyncLifetime
{
    /// <summary>The test-only subscription on every topic.</summary>
    public const string TapSubscription = "test-tap";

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
                .WithTopic(AlertEscalatedTopic, TapSubscription);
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
