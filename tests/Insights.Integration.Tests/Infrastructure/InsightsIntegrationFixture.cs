using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Auditing;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Insights.Api.Features.ProjectEvents;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Insights.Api.Infrastructure.Telemetry;
using Insights.Migrator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Wolverine;

namespace Insights.Integration.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the Insights integration tests: PostgreSQL 18 and the Service Bus emulator in Testcontainers,
/// with an <c>insights</c> subscription on the topic of every consumed event, a database migrated by the real migrator,
/// and the real API on it, consuming from the emulator.
/// </summary>
public sealed class InsightsIntegrationFixture : IAsyncLifetime
{
    /// <summary>The context's own subscription: the context name (MessagingTopology.SubscriptionFor).</summary>
    public const string ContextSubscription = "insights";

    /// <summary>The audience the context accepts, as the AppHost passes it.</summary>
    public const string Audience = "carebridge-insights";

    // Never opened: the hosts the tests start themselves do not consume from the broker.
    private const string StubbedBroker = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";

    private readonly PostgresFixture _postgres = new();
    private readonly InsightsServiceBus _serviceBus = new();
    private readonly TestTokenIssuer _tokens = new();
    private InsightsApi? _api;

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
        _api = new InsightsApi(Database.ConnectionString, _serviceBus.ConnectionString, _tokens);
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

    /// <summary>Creates an HTTP client for the running API that calls it as <paramref name="persona"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = (_api ?? throw new InvalidOperationException("The API is not running. Use the fixture only in [IntegrationFact] tests.")).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <summary>
    /// Starts another API host on a database, with the broker stubbed: the tests hand it events through its Wolverine and
    /// read it through HTTP. Dispose it before starting the next.
    /// </summary>
    /// <param name="database">The database, migrated.</param>
    /// <returns>The host.</returns>
    public WebApplicationFactory<Program> StartHost(PostgresDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        var host = new InsightsApi(database.ConnectionString, StubbedBroker, _tokens, stubTransports: true);
        host.StartServer();
        return host;
    }

    /// <summary>Creates a client of a host started with <see cref="StartHost"/>, as <paramref name="persona"/>.</summary>
    /// <param name="host">The host.</param>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(WebApplicationFactory<Program> host, Persona persona)
    {
        ArgumentNullException.ThrowIfNull(host);

        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <summary>Creates another empty database on the same server.</summary>
    /// <param name="prefix">The database name prefix.</param>
    /// <returns>The database.</returns>
    public Task<PostgresDatabase> CreateDatabaseAsync(string prefix) => _postgres.CreateDatabaseAsync(prefix, CancellationToken);

    /// <summary>
    /// Runs the real migration worker (Insights.Migrator) against a database: EF Core migrations, Wolverine's message
    /// store, then the projection rebuild when it is due or <paramref name="rebuild"/> asks for it.
    /// </summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <param name="rebuild">Whether to force a rebuild, as <c>--rebuild-projections</c> does.</param>
    /// <returns>The migrator's exit code: 0 on success.</returns>
    public static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken, bool rebuild = false)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{InsightsDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddRebuildSwitch(rebuild ? [MigratorHostingExtensions.RebuildSwitch] : []);
        builder.AddInsightsMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <summary>Opens a context on a database with the provider options of the API and the migrator.</summary>
    /// <param name="connectionString">The database.</param>
    /// <returns>The context.</returns>
    public static InsightsDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<InsightsDbContext>();
        options.UseCareBridgeNpgsql(connectionString).AddInterceptors(new AuditingSaveChangesInterceptor(TimeProvider.System));
        return new InsightsDbContext(options.Options);
    }

    /// <summary>Archives and projects events into a database, as the consumer does, each in its own transaction.</summary>
    /// <param name="database">The database.</param>
    /// <param name="events">The events and their ids.</param>
    /// <returns>A task that completes when every event is projected.</returns>
    public static async Task ProjectAsync(PostgresDatabase database, IEnumerable<(Guid EventId, object Event)> events)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(events);

        using var meters = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var projector = new EventProjector(TimeProvider.System, new InsightsMetrics(meters.GetRequiredService<IMeterFactory>()), NullLogger<EventProjector>.Instance);
        foreach (var (eventId, @event) in events)
        {
            await using var db = Open(database.ConnectionString);
            await projector.ProjectAsync(db, eventId, @event, CancellationToken);
        }
    }

    /// <summary>
    /// Archives and projects events into a database all at once, as a consumer with that many handlers in parallel does:
    /// each in its own transaction on its own connection, released together once every connection is open. Nothing is
    /// retried, so a lost race is an exception.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="events">The events and their ids.</param>
    /// <returns>The exceptions the projections threw: none when every event was projected at the first attempt.</returns>
    public static async Task<IReadOnlyList<Exception>> ProjectConcurrentlyAsync(PostgresDatabase database, IReadOnlyCollection<(Guid EventId, object Event)> events)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(events);

        using var meters = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var projector = new EventProjector(TimeProvider.System, new InsightsMetrics(meters.GetRequiredService<IMeterFactory>()), NullLogger<EventProjector>.Instance);
        var opened = 0;
        var allOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        // Room on the test server (100 connections): close what the earlier tests' pools keep idle. Unpooled: these
        // connections close with their contexts instead of idling in a pool after the call.
        NpgsqlConnection.ClearAllPools();
        var unpooled = new NpgsqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString;
        var projections = events.Select(entry => Task.Run(
            async () =>
            {
                await using var db = Open(unpooled);
                try
                {
                    await db.Database.OpenConnectionAsync(CancellationToken);
                }
                finally
                {
                    if (Interlocked.Increment(ref opened) == events.Count)
                    {
                        allOpen.SetResult();
                    }
                }

                await start.Task;
                try
                {
                    await projector.ProjectAsync(db, entry.EventId, entry.Event, CancellationToken);
                }
                catch (Exception exception) when (exception is DbUpdateException or PostgresException)
                {
                    failures.Add(exception);
                }
            },
            CancellationToken)).ToList();

        await allOpen.Task.WaitAsync(CancellationToken);
        start.SetResult();
        await Task.WhenAll(projections);
        return [.. failures];
    }

    /// <summary>Computes the checksum of a database's live projections.</summary>
    /// <param name="database">The database.</param>
    /// <returns>The checksum.</returns>
    public static async Task<string> ChecksumAsync(PostgresDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        await using var db = Open(database.ConnectionString);
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken);
        var (checksum, _) = await ProjectionChecksum.ComputeAsync(db.Database, "public", CancellationToken);
        await transaction.CommitAsync(CancellationToken);
        return checksum;
    }

    /// <summary>Runs a scalar query against a database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query, with an optional <c>@id</c> parameter.</param>
    /// <param name="id">The value of <c>@id</c>.</param>
    /// <returns>The value as a number.</returns>
    public static async Task<long> ScalarAsync(PostgresDatabase database, string sql, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(database);

        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        if (id is { } value)
        {
            command.Parameters.AddWithValue("id", value);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Sends an event to its topic, as the producing context's outbox does, with the event id as message id.</summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="messageId">The message id (the event id); a new one when omitted.</param>
    /// <returns>The message id.</returns>
    public Task<Guid> SendAsync<TEvent>(TEvent integrationEvent, Guid? messageId = null)
        where TEvent : class, IIntegrationEvent =>
        SendAsync((object)integrationEvent, messageId);

    /// <summary>Sends an event of any consumed type to its topic.</summary>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="messageId">The message id (the event id); a new one when omitted.</param>
    /// <returns>The message id.</returns>
    public async Task<Guid> SendAsync(object integrationEvent, Guid? messageId = null)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        var id = messageId ?? Guid.CreateVersion7();
        var descriptor = IntegrationEventDescriptor.For(integrationEvent.GetType());
        var message = new ServiceBusMessage(BinaryData.FromString(JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), IntegrationEventJson.Options)))
        {
            MessageId = id.ToString(),
            Subject = descriptor.MessageTypeName,
            ContentType = "application/json",
        };

        await using var sender = _serviceBus.Client.CreateSender(MessagingTopology.TopicFor(integrationEvent.GetType()));
        await sender.SendMessageAsync(message, CancellationToken);
        return id;
    }

    /// <summary>The real API on a migrated database, consuming from the emulator (or stubbed), trusting the test token issuer.</summary>
    private sealed class InsightsApi(string databaseConnectionString, string brokerConnectionString, TestTokenIssuer tokens, bool stubTransports = false)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseCareBridgeTestTokens(tokens, Audience);
            builder.UseSetting($"ConnectionStrings:{InsightsDbContext.ConnectionName}", databaseConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", brokerConnectionString);

            // One node per database: no leader election, so the durability agents start at once.
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
            if (stubTransports)
            {
                builder.ConfigureServices(services => services.DisableAllExternalWolverineTransports());
            }
        }
    }

    /// <summary>The emulator with the topic of every consumed event, each with the insights subscription.</summary>
    private sealed class InsightsServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig() =>
            ConsumedEvents.Types.Aggregate(
                new ServiceBusEmulatorConfig(),
                (config, type) => config.WithTopic(MessagingTopology.TopicFor(type), ContextSubscription));
    }
}

/// <summary>
/// The tests that share one <see cref="InsightsIntegrationFixture"/>. One collection, so no two Wolverine hosts
/// start in parallel in one process, which Wolverine does not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class InsightsIntegrationTestGroup : ICollectionFixture<InsightsIntegrationFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Insights.Integration";
}
