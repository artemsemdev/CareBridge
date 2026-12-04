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
using Coordination.Api.Features.AppointmentSettings;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Contracts;
using Coordination.Migrator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using AlertRaised = Monitoring.Contracts.AlertRaised;

namespace Coordination.Integration.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the Coordination integration tests: PostgreSQL 18 and the Service Bus emulator in
/// Testcontainers, a database migrated by the real migrator, and the real API on it, publishing to the emulator.
/// </summary>
/// <remarks>
/// Every topic the context publishes to has a test-only <see cref="TapSubscription"/>, from which tests read the exact
/// message the API put on the wire. The topic of monitoring's <see cref="AlertRaised"/>, which the context consumes
/// (#77), has the context's <see cref="ContextSubscription"/> as the AppHost declares it, and
/// <see cref="SendAsync{TEvent}"/> puts an event on it as monitoring's host would. Declare a topic for each new event in
/// <see cref="CoordinationServiceBus"/>.
/// <para>
/// The API runs on <see cref="Clock"/>, a fake clock the tests can move forward, and with a missed-appointment grace
/// period of <see cref="MissedGracePeriod"/>, so a booked appointment's scheduled check fires within seconds.
/// </para>
/// </remarks>
public sealed class CoordinationIntegrationFixture : IAsyncLifetime
{
    /// <summary>The test-only subscription on every topic.</summary>
    public const string TapSubscription = "test-tap";

    /// <summary>The context's subscription on the topics it consumes, as the API listens on it and the AppHost declares it.</summary>
    public const string ContextSubscription = "coordination";

    /// <summary>The audience the context accepts, as the AppHost passes it.</summary>
    public const string Audience = "carebridge-coordination";

    /// <summary>The grace period after an appointment's start before it counts as missed, in the API under test.</summary>
    public static readonly TimeSpan MissedGracePeriod = TimeSpan.FromSeconds(2);

    private readonly PostgresFixture _postgres = new();
    private readonly CoordinationServiceBus _serviceBus = new();
    private readonly TestTokenIssuer _tokens = new();
    private CoordinationApi? _api;

    /// <summary>Gets the topic of <see cref="TaskCreated"/>.</summary>
    public static string TaskCreatedTopic => MessagingTopology.TopicFor<TaskCreated>();

    /// <summary>Gets the topic of <see cref="TaskAssigned"/>.</summary>
    public static string TaskAssignedTopic => MessagingTopology.TopicFor<TaskAssigned>();

    /// <summary>Gets the topic of <see cref="TaskStatusChanged"/>.</summary>
    public static string TaskStatusChangedTopic => MessagingTopology.TopicFor<TaskStatusChanged>();

    /// <summary>Gets the topic of <see cref="TaskCompleted"/>.</summary>
    public static string TaskCompletedTopic => MessagingTopology.TopicFor<TaskCompleted>();

    /// <summary>Gets the topic of <see cref="AppointmentBooked"/>.</summary>
    public static string AppointmentBookedTopic => MessagingTopology.TopicFor<AppointmentBooked>();

    /// <summary>Gets the topic of <see cref="AppointmentStatusChanged"/>.</summary>
    public static string AppointmentStatusChangedTopic => MessagingTopology.TopicFor<AppointmentStatusChanged>();

    /// <summary>Gets the topic of <see cref="AppointmentCompleted"/>.</summary>
    public static string AppointmentCompletedTopic => MessagingTopology.TopicFor<AppointmentCompleted>();

    /// <summary>Gets the topic of <see cref="AppointmentMissed"/>.</summary>
    public static string AppointmentMissedTopic => MessagingTopology.TopicFor<AppointmentMissed>();

    /// <summary>Gets the topic of monitoring's <see cref="AlertRaised"/>, which the context consumes.</summary>
    public static string AlertRaisedTopic => MessagingTopology.TopicFor<AlertRaised>();

    /// <summary>Gets the API's clock: the wall clock until a test moves it forward.</summary>
    public AdjustableClock Clock { get; } = new();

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
        _api = new CoordinationApi(Database.ConnectionString, _serviceBus.ConnectionString, _tokens, Clock);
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
    /// Runs the real migration worker (Coordination.Migrator) against a database: EF Core migrations and Wolverine's
    /// message store. The context seeds nothing.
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
            [$"ConnectionStrings:{CoordinationDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddCoordinationMigrator();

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
    public async Task<ServiceBusReceivedMessage> ReadTapAsync(string topic, Guid id, TimeSpan timeout) =>
        (await ReadTapAsync(topic, id, 1, timeout))[0];

    /// <summary>
    /// Reads (and completes) messages from the <see cref="TapSubscription"/> of a topic until <paramref name="count"/>
    /// of them mention <paramref name="id"/>: for an entity that publishes several events on one topic.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="id">An identifier in the message body.</param>
    /// <param name="count">How many messages to wait for.</param>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>The messages in the order the broker delivered them.</returns>
    public async Task<IReadOnlyList<ServiceBusReceivedMessage>> ReadTapAsync(string topic, Guid id, int count, TimeSpan timeout)
    {
        await using var receiver = _serviceBus.Client.CreateReceiver(topic, TapSubscription);
        var found = new List<ServiceBusReceivedMessage>();
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var batch = await receiver.ReceiveMessagesAsync(20, TimeSpan.FromSeconds(2), CancellationToken);
            foreach (var message in batch)
            {
                await receiver.CompleteMessageAsync(message, CancellationToken);
                if (found.Count < count && message.Body.ToString().Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(message);
                }
            }

            if (found.Count == count)
            {
                return found;
            }
        }

        throw new TimeoutException($"{found.Count} of {count} messages for {id} on {topic}/{TapSubscription}.");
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
    /// The real API on the migrated database, publishing to the emulator, trusting the test token issuer, on the fixture's
    /// clock (with the database's microsecond precision, as in production) and a short missed-appointment grace period.
    /// </summary>
    private sealed class CoordinationApi(string databaseConnectionString, string brokerConnectionString, TestTokenIssuer tokens, TimeProvider clock)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseCareBridgeTestTokens(tokens, Audience);
            builder.UseSetting($"ConnectionStrings:{CoordinationDbContext.ConnectionName}", databaseConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", brokerConnectionString);

            // One node per database: no leader election, so the durability agents start at once.
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
            builder.UseSetting(
                $"{AppointmentOptions.SectionName}:{nameof(AppointmentOptions.MissedGracePeriod)}",
                MissedGracePeriod.ToString("c", CultureInfo.InvariantCulture));
            builder.ConfigureServices(services =>
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(clock))));
        }
    }

    /// <summary>The emulator with the context's topics, each with the test tap.</summary>
    private sealed class CoordinationServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig() =>
            new ServiceBusEmulatorConfig()
                .WithTopic(TaskCreatedTopic, TapSubscription)
                .WithTopic(TaskAssignedTopic, TapSubscription)
                .WithTopic(TaskStatusChangedTopic, TapSubscription)
                .WithTopic(TaskCompletedTopic, TapSubscription)
                .WithTopic(AppointmentBookedTopic, TapSubscription)
                .WithTopic(AppointmentStatusChangedTopic, TapSubscription)
                .WithTopic(AppointmentCompletedTopic, TapSubscription)
                .WithTopic(AppointmentMissedTopic, TapSubscription)
                .WithTopic(AlertRaisedTopic, ContextSubscription, TapSubscription);
    }
}

/// <summary>
/// The tests that share one <see cref="CoordinationIntegrationFixture"/>. One collection, so no two Wolverine hosts
/// start in parallel in one process, which Wolverine does not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CoordinationIntegrationTestGroup : ICollectionFixture<CoordinationIntegrationFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Coordination.Integration";
}
