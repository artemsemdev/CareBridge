using System.Globalization;
using System.Net.Http.Json;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Messaging.Sample.Consumer;
using Messaging.Sample.Contracts;
using Messaging.Sample.Producer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BuildingBlocks.Messaging.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the messaging tests: PostgreSQL 18 and the Service Bus emulator in Testcontainers, each
/// sample database migrated by its real migration worker, and the sample producer and consumer APIs running on Kestrel
/// in this process.
/// </summary>
/// <remarks>
/// Every topic has the consumer's subscription and a test-only <see cref="TapSubscription"/>, from which tests read
/// the exact message the producer put on the wire.
/// </remarks>
public sealed class MessagingFixture : IAsyncLifetime
{
    /// <summary>The test-only subscription on every topic.</summary>
    public const string TapSubscription = "test-tap";

    /// <summary>The consumer's retry back-off in the tests: 3 attempts in all.</summary>
    public static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500)];

    private readonly PostgresFixture _postgres = new();
    private readonly SampleServiceBus _serviceBus = new();
    private readonly List<WebApplication> _extraApps = [];

    /// <summary>Gets the running producer API.</summary>
    public WebApplication Producer { get; private set; } = null!;

    /// <summary>Gets the running consumer API.</summary>
    public WebApplication Consumer { get; private set; } = null!;

    /// <summary>Gets an HTTP client for the producer.</summary>
    public HttpClient ProducerClient { get; private set; } = null!;

    /// <summary>Gets the producer's database.</summary>
    public PostgresDatabase ProducerDatabase { get; private set; } = null!;

    /// <summary>Gets the consumer's database.</summary>
    public PostgresDatabase ConsumerDatabase { get; private set; } = null!;

    /// <summary>Gets a Service Bus client for the emulator.</summary>
    public ServiceBusClient Broker => _serviceBus.Client;

    /// <summary>Gets the emulator's connection string.</summary>
    public string BrokerConnectionString => _serviceBus.ConnectionString;

    /// <summary>Gets the topic of <see cref="IntakeRegistered"/>.</summary>
    public static string IntakeRegisteredTopic => MessagingTopology.TopicFor<IntakeRegistered>();

    /// <summary>Gets the topic of <see cref="IntakeFollowUpDue"/>.</summary>
    public static string IntakeFollowUpDueTopic => MessagingTopology.TopicFor<IntakeFollowUpDue>();

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        await Task.WhenAll(_postgres.InitializeAsync().AsTask(), _serviceBus.InitializeAsync().AsTask());

        ProducerDatabase = await _postgres.CreateDatabaseAsync("producer", CancellationToken);
        ConsumerDatabase = await _postgres.CreateDatabaseAsync("consumer", CancellationToken);
        await MigrateProducerAsync(ProducerDatabase.ConnectionString);
        await MigrateConsumerAsync(ConsumerDatabase.ConnectionString);

        Consumer = ConsumerApp.Build([], builder => Configure(builder, ConsumerDbContext.ConnectionName, ConsumerDatabase.ConnectionString, BrokerConnectionString));
        await Consumer.StartAsync(CancellationToken);

        Producer = ProducerApp.Build([], builder => Configure(builder, ProducerDbContext.ConnectionName, ProducerDatabase.ConnectionString, BrokerConnectionString));
        await Producer.StartAsync(CancellationToken);
        ProducerClient = new HttpClient { BaseAddress = new Uri(Producer.Urls.First()) };
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ProducerClient?.Dispose();
        foreach (var app in _extraApps)
        {
            await StopAsync(app);
        }

        await StopAsync(Producer);
        await StopAsync(Consumer);
        await _serviceBus.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    /// <summary>Runs the producer's migration worker (EF Core migrations, then Wolverine's message store).</summary>
    /// <param name="connectionString">The database.</param>
    /// <returns>A task that completes when the worker has exited with 0.</returns>
    public static async Task MigrateProducerAsync(string connectionString) =>
        (await RunMigratorAsync(ProducerDbContext.ConnectionName, connectionString, builder => builder.AddProducerMigration())).ShouldBe(0);

    /// <summary>Runs the consumer's migration worker (EF Core migrations, then Wolverine's message store).</summary>
    /// <param name="connectionString">The database.</param>
    /// <returns>A task that completes when the worker has exited with 0.</returns>
    public static async Task MigrateConsumerAsync(string connectionString) =>
        (await RunMigratorAsync(ConsumerDbContext.ConnectionName, connectionString, builder => builder.AddConsumerMigration())).ShouldBe(0);

    /// <summary>Creates and migrates another producer database.</summary>
    /// <param name="prefix">The database name prefix.</param>
    /// <returns>The database.</returns>
    public async Task<PostgresDatabase> CreateProducerDatabaseAsync(string prefix)
    {
        var database = await _postgres.CreateDatabaseAsync(prefix, CancellationToken);
        await MigrateProducerAsync(database.ConnectionString);
        return database;
    }

    /// <summary>Starts another producer API over <paramref name="database"/>; the fixture stops it at the end.</summary>
    /// <param name="database">Its database.</param>
    /// <param name="brokerConnectionString">The broker it talks to.</param>
    /// <param name="settings">Extra configuration.</param>
    /// <returns>The running producer.</returns>
    public async Task<WebApplication> StartProducerAsync(PostgresDatabase database, string brokerConnectionString, IDictionary<string, string?>? settings = null)
    {
        var app = ProducerApp.Build([], builder =>
        {
            Configure(builder, ProducerDbContext.ConnectionName, database.ConnectionString, brokerConnectionString);
            if (settings is not null)
            {
                builder.Configuration.AddInMemoryCollection(settings);
            }
        });
        _extraApps.Add(app);
        await app.StartAsync(CancellationToken);
        return app;
    }

    /// <summary>Registers an intake through the producer API and expects 201.</summary>
    /// <param name="referenceCode">The reference.</param>
    /// <param name="followUpAfterSeconds">Schedules a follow-up.</param>
    /// <param name="client">Another producer's client.</param>
    /// <returns>The intake.</returns>
    public async Task<IntakeResponse> RegisterAsync(string referenceCode, int? followUpAfterSeconds = null, HttpClient? client = null)
    {
        using var response = await (client ?? ProducerClient).PostAsJsonAsync("/intakes", new RegisterIntake(referenceCode, followUpAfterSeconds), CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<IntakeResponse>(CancellationToken)).ShouldNotBeNull();
    }

    /// <summary>Reads what the consumer handled for an intake, straight from its database.</summary>
    /// <param name="intakeId">The intake.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The handled events, oldest first.</returns>
    public async Task<List<HandledEvent>> HandledAsync(Guid intakeId, CancellationToken cancellationToken = default)
    {
        await using var scope = Consumer.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsumerDbContext>();
        return await db.HandledEvents.AsNoTracking().Where(handled => handled.IntakeId == intakeId).OrderBy(handled => handled.Id).ToListAsync(cancellationToken);
    }

    /// <summary>Reads what the consumer handled for a reference.</summary>
    /// <param name="referenceCode">The reference.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The handled events.</returns>
    public async Task<List<HandledEvent>> HandledByReferenceAsync(string referenceCode, CancellationToken cancellationToken = default)
    {
        await using var scope = Consumer.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsumerDbContext>();
        return await db.HandledEvents.AsNoTracking().Where(handled => handled.ReferenceCode == referenceCode).ToListAsync(cancellationToken);
    }

    /// <summary>Runs a scalar query against a database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <returns>The value as a number.</returns>
    public static async Task<long> ScalarAsync(PostgresDatabase database, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads (and completes) messages from the <see cref="TapSubscription"/> of a topic until one mentions
    /// <paramref name="intakeId"/>.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="intakeId">The intake.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>The message as the broker delivered it.</returns>
    public async Task<ServiceBusReceivedMessage> ReadTapAsync(string topic, Guid intakeId, TimeSpan timeout)
    {
        await using var receiver = Broker.CreateReceiver(topic, TapSubscription);
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var batch = await receiver.ReceiveMessagesAsync(20, TimeSpan.FromSeconds(2), CancellationToken);
            ServiceBusReceivedMessage? found = null;
            foreach (var message in batch)
            {
                await receiver.CompleteMessageAsync(message, CancellationToken);
                if (found is null && message.Body.ToString().Contains(intakeId.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    found = message;
                }
            }

            if (found is not null)
            {
                return found;
            }
        }

        throw new TimeoutException($"No message for intake {intakeId} on {topic}/{TapSubscription}.");
    }

    private static void Configure(WebApplicationBuilder builder, string connectionName, string databaseConnectionString, string brokerConnectionString)
    {
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{connectionName}"] = databaseConnectionString,
            ["ConnectionStrings:messaging"] = brokerConnectionString,

            // One node per database: no leader election, so the durability agents start at once.
            ["Messaging:Durability"] = "Solo",
            ["Messaging:RetryDelays:0"] = RetryDelays[0].ToString("c", CultureInfo.InvariantCulture),
            ["Messaging:RetryDelays:1"] = RetryDelays[1].ToString("c", CultureInfo.InvariantCulture),
            ["Messaging:DeadLetterPollInterval"] = "00:00:01",
            ["Messaging:BrokerTryTimeout"] = "00:00:05",
            ["Messaging:BrokerMaxRetries"] = "1",
            ["Logging:LogLevel:Default"] = "Warning",
        });
    }

    private static async Task<int> RunMigratorAsync(string connectionName, string connectionString, Action<HostApplicationBuilder> register)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{connectionName}"] = connectionString,
        });
        register(builder);

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(CancellationToken);
    }

    private static async Task StopAsync(WebApplication? app)
    {
        if (app is null)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await app.StopAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopping took too long; disposing still releases the host.
        }

        await app.DisposeAsync();
    }

    /// <summary>The emulator with the sample topology plus the test tap.</summary>
    private sealed class SampleServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig() =>
            new ServiceBusEmulatorConfig()
                .WithTopic(IntakeRegisteredTopic, SampleContexts.Consumer, TapSubscription)
                .WithTopic(IntakeFollowUpDueTopic, SampleContexts.Consumer, TapSubscription);
    }
}

/// <summary>The tests that share one <see cref="MessagingFixture"/>.</summary>
[CollectionDefinition(Name)]
public sealed class MessagingTestGroup : ICollectionFixture<MessagingFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Messaging";
}
