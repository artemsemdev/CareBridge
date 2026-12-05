using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Contracts;
using CareManagement.Migrator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Resilience.Tests.Infrastructure;

/// <summary>
/// The system under test for the resilience scenarios (#92): the real CareManagement API, on a database migrated by
/// its real migrator, publishing through its outbox to the Service Bus emulator and consuming coordination's events
/// through its durable inbox. The API reaches PostgreSQL through <see cref="Database"/>'s proxy and the broker through
/// <see cref="Broker"/>'s proxy, so a test can take either away (<see cref="TcpProxy.Cut"/>) or restart PostgreSQL
/// (<see cref="RestartDatabaseAsync"/>) while the API keeps running.
/// </summary>
/// <remarks>
/// The tests themselves talk to the emulator and to PostgreSQL directly, never through a proxy: they read every message
/// on the wire from a test-only <see cref="TapSubscription"/> on each topic and query the database while the API cannot.
/// </remarks>
public sealed partial class ResilienceFixture : IAsyncLifetime
{
    /// <summary>The audience the context accepts.</summary>
    public const string Audience = "carebridge-care-management";

    /// <summary>The test-only subscription on every topic.</summary>
    public const string TapSubscription = "test-tap";

    /// <summary>The context's subscription name, as the API registers it.</summary>
    public const string ContextSubscription = "care-management";

    /// <summary>The handler's back-off in these tests: 3 attempts in all, then the dead letters.</summary>
    public static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500)];

    private static readonly Type[] PublishedEvents =
    [
        typeof(CaseOpened), typeof(CaseStatusChanged), typeof(CarePlanActivated), typeof(MilestoneCompleted),
        typeof(MilestoneSkipped), typeof(MilestoneMissed),
    ];

    private static readonly Type[] ConsumedEvents = [typeof(Coordination.Contracts.TaskCompleted), typeof(Coordination.Contracts.AppointmentCompleted)];

    private readonly PostgresFixture _postgres = new();
    private readonly ResilienceServiceBus _serviceBus = new();
    private readonly TestTokenIssuer _tokens = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ServiceBusReceivedMessage>> _tapped = new(StringComparer.Ordinal);
    private CareManagementApi? _api;
    private string _databaseName = null!;

    /// <summary>Gets the proxy between the API and PostgreSQL.</summary>
    public TcpProxy Database { get; private set; } = null!;

    /// <summary>Gets the proxy between the API and the broker.</summary>
    public TcpProxy Broker { get; private set; } = null!;

    /// <summary>Gets a Service Bus client for the emulator, not through the proxy.</summary>
    public ServiceBusClient BrokerClient => _serviceBus.Client;

    /// <summary>
    /// Gets a connection string for the API's database, straight to the server (not through the proxy) and without
    /// pooling, so it works at once after a restart. It is what an operator gives the dead-letter tool.
    /// </summary>
    public string DirectConnectionString
    {
        get
        {
            var server = _postgres.ServerEndPoint;
            return new NpgsqlConnectionStringBuilder(_postgres.ServerConnectionString)
            {
                Host = server.Host,
                Port = server.Port,
                Database = _databaseName,
                Pooling = false,
            }.ConnectionString;
        }
    }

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

        var database = await _postgres.CreateDatabaseAsync("resilience", CancellationToken);
        _databaseName = database.Name;
        (await MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0, "the migrator exits with 0");

        Database = new TcpProxy(() => _postgres.ServerEndPoint);
        var brokerEndpoint = EndpointPattern().Match(_serviceBus.ConnectionString);
        brokerEndpoint.Success.ShouldBeTrue("the emulator's connection string has an endpoint");
        var brokerTarget = new DnsEndPoint(
            brokerEndpoint.Groups["host"].Value,
            brokerEndpoint.Groups["port"].Success ? int.Parse(brokerEndpoint.Groups["port"].Value, CultureInfo.InvariantCulture) : 5672);
        Broker = new TcpProxy(() => brokerTarget);

        var apiDatabase = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            Host = IPAddress.Loopback.ToString(),
            Port = Database.Port,

            // Fail fast while the server is away, instead of waiting the default 15 s per connection attempt.
            Timeout = 3,
        }.ConnectionString;
        var apiBroker = EndpointPattern().Replace(_serviceBus.ConnectionString, $"Endpoint=sb://127.0.0.1:{Broker.Port}", 1);

        _api = new CareManagementApi(apiDatabase, apiBroker, _tokens);
        _api.StartServer();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        if (Broker is not null)
        {
            await Broker.DisposeAsync();
        }

        if (Database is not null)
        {
            await Database.DisposeAsync();
        }

        await _serviceBus.DisposeAsync();
        await _postgres.DisposeAsync();
        _tokens.Dispose();
    }

    /// <summary>Stops PostgreSQL, as a crash or a restart does: every connection drops; the data stays.</summary>
    /// <returns>A task that completes when the server is stopped.</returns>
    public Task StopDatabaseAsync() => _postgres.StopServerAsync(CancellationToken);

    /// <summary>Starts PostgreSQL again after <see cref="StopDatabaseAsync"/> and waits until it accepts connections.</summary>
    /// <returns>A task that completes when the server is ready.</returns>
    public Task StartDatabaseAsync() => _postgres.StartServerAsync(CancellationToken);

    /// <summary>Restarts PostgreSQL.</summary>
    /// <returns>A task that completes when the server is ready again.</returns>
    public async Task RestartDatabaseAsync()
    {
        await StopDatabaseAsync();
        await StartDatabaseAsync();
    }

    /// <summary>Creates an HTTP client for the running API that calls it as <paramref name="persona"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <summary>Posts a new case (an intake) as the coordinator, with a synthetic patient reference.</summary>
    /// <param name="client">The client.</param>
    /// <param name="patientRef">The synthetic patient reference.</param>
    /// <returns>The response; the caller disposes it.</returns>
    public static Task<HttpResponseMessage> PostCaseAsync(HttpClient client, string patientRef)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PostAsJsonAsync(
            "/api/v1/cases",
            new { patientRef, primaryDiagnosis = "I50.9", dischargeDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) },
            CancellationToken);
    }

    /// <summary>Reads the id of a created case from the response.</summary>
    /// <param name="response">A 201 response.</param>
    /// <returns>The case id.</returns>
    public static async Task<Guid> CaseIdAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<IdOnly>(CancellationToken)).ShouldNotBeNull().Id;
    }

    /// <summary>
    /// Waits for the first message of <typeparamref name="TEvent"/> on its topic's tap whose payload matches. Every
    /// tapped message is kept, so reading one event never loses another.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="match">Which event.</param>
    /// <param name="timeout">How long to wait; 60 seconds by default.</param>
    /// <returns>The message and its payload.</returns>
    public async Task<(ServiceBusReceivedMessage Message, TEvent Event)> ReadAsync<TEvent>(Func<TEvent, bool> match, TimeSpan? timeout = null)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(match);

        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(60));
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
    /// every tapped message whose event matches, copies included: for "exactly once" and "none" checks.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="match">Which events.</param>
    /// <param name="quietPeriod">How long the tap must stay empty.</param>
    /// <returns>The matching messages, oldest first.</returns>
    public async Task<IReadOnlyList<(ServiceBusReceivedMessage Message, TEvent Event)>> ReadAllAsync<TEvent>(Func<TEvent, bool> match, TimeSpan quietPeriod)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(match);

        while (await DrainTapAsync<TEvent>(quietPeriod) > 0)
        {
            // Keep reading until the tap stays empty for the whole quiet period.
        }

        return [.. Tapped<TEvent>().Where(tapped => match(tapped.Event))];
    }

    /// <summary>
    /// Puts an event on its topic as coordination's Wolverine host would: the versioned alias in <c>Subject</c>, the
    /// contract JSON as the body and a message id (the consumer's inbox key).
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="messageId">The message id; a new one by default.</param>
    /// <returns>The message id.</returns>
    public async Task<Guid> SendAsync<TEvent>(TEvent integrationEvent, Guid? messageId = null)
        where TEvent : class, IIntegrationEvent
    {
        var message = new ServiceBusMessage(BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(integrationEvent, IntegrationEventJson.Options)))
        {
            MessageId = (messageId ?? Guid.CreateVersion7()).ToString(),
            Subject = IntegrationEventDescriptor.For<TEvent>().MessageTypeName,
            ContentType = "application/json",
        };

        await using var sender = BrokerClient.CreateSender(MessagingTopology.TopicFor<TEvent>());
        await sender.SendMessageAsync(message, CancellationToken);
        return Guid.Parse(message.MessageId);
    }

    /// <summary>
    /// Reads every topic's tap until it stays empty for <paramref name="quietPeriod"/> and returns the message id of
    /// every message tapped so far, on any topic.
    /// </summary>
    /// <param name="quietPeriod">How long each tap must stay empty.</param>
    /// <returns>The message ids.</returns>
    public async Task<IReadOnlySet<string>> DrainAllTapsAsync(TimeSpan quietPeriod)
    {
        await ReadAllAsync<CaseOpened>(_ => true, quietPeriod);
        await ReadAllAsync<CaseStatusChanged>(_ => true, quietPeriod);
        await ReadAllAsync<CarePlanActivated>(_ => true, quietPeriod);
        await ReadAllAsync<MilestoneCompleted>(_ => true, quietPeriod);
        await ReadAllAsync<MilestoneSkipped>(_ => true, quietPeriod);
        await ReadAllAsync<MilestoneMissed>(_ => true, quietPeriod);
        return _tapped.Values.SelectMany(messages => messages).Select(message => message.MessageId).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Reads the ids of the envelopes in the API's outbox.</summary>
    /// <returns>The envelope ids.</returns>
    public async Task<IReadOnlyList<Guid>> OutboxIdsAsync()
    {
        await using var connection = new NpgsqlConnection(DirectConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand("select id from wolverine.wolverine_outgoing_envelopes", connection);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(CancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    /// <summary>Runs a scalar query against the API's database, straight to the server.</summary>
    /// <param name="sql">The query.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <returns>The value as a number.</returns>
    public async Task<long> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        await using var connection = new NpgsqlConnection(DirectConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Runs a statement against the API's database, straight to the server.</summary>
    /// <param name="sql">The statement.</param>
    /// <returns>A task that completes when it has run.</returns>
    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(DirectConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(CancellationToken);
    }

    private static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken)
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

    [GeneratedRegex(@"Endpoint=sb://(?<host>[^:;/]+)(:(?<port>\d+))?")]
    private static partial Regex EndpointPattern();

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
        await using var receiver = BrokerClient.CreateReceiver(topic, TapSubscription);
        var batch = await receiver.ReceiveMessagesAsync(50, wait, CancellationToken);
        foreach (var message in batch)
        {
            await receiver.CompleteMessageAsync(message, CancellationToken);
            buffer.Enqueue(message);
        }

        return batch.Count;
    }

    private sealed record IdOnly(Guid Id);

    /// <summary>The emulator with care-management's topology and the test tap on every topic.</summary>
    private sealed class ResilienceServiceBus : ServiceBusEmulatorFixture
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

    /// <summary>The real API, reaching PostgreSQL and the broker through the proxies, trusting the test token issuer.</summary>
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
            builder.UseSetting("Messaging:RetryDelays:0", RetryDelays[0].ToString("c", CultureInfo.InvariantCulture));
            builder.UseSetting("Messaging:RetryDelays:1", RetryDelays[1].ToString("c", CultureInfo.InvariantCulture));
            builder.UseSetting("Messaging:DeadLetterPollInterval", "00:00:01");

            // A broker call gives up after 5 s and one retry, so the outbox notices the outage quickly.
            builder.UseSetting("Messaging:BrokerTryTimeout", "00:00:05");
            builder.UseSetting("Messaging:BrokerMaxRetries", "1");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
            builder.UseSetting("CareManagement:MilestoneScheduler:Enabled", "false");
        }
    }
}

/// <summary>
/// The resilience scenarios share one <see cref="ResilienceFixture"/> and run one after another: one Wolverine host per
/// process, and each scenario takes a dependency away from it.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ResilienceTestGroup : ICollectionFixture<ResilienceFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Resilience";
}
