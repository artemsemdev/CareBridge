using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Audit.Api.Features.RecordEvents;
using Audit.Api.Infrastructure.Persistence;
using Audit.Api.Tests.Infrastructure;
using Audit.Domain.Records;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Messaging.Outbox;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace Audit.Integration.Tests.Infrastructure;

/// <summary>
/// Real infrastructure for the audit integration tests: PostgreSQL 18 and the Service Bus emulator in Testcontainers,
/// a database migrated by the real migrator with its append-only runtime login, and the real API on it, connected as
/// that login and consuming from the emulator.
/// </summary>
/// <remarks>
/// The emulator has every topic of every audited event (<see cref="AuditedEvents"/>), each with the <c>audit</c>
/// subscription the AppHost declares. <see cref="SendJsonAsync"/> puts an event on its topic as the producer's outbox
/// would: the versioned alias in <c>Subject</c>, the event id as the message id, the CloudEvents time.
/// </remarks>
public sealed class AuditIntegrationFixture : IAsyncLifetime
{
    /// <summary>The audience the context accepts, as the AppHost passes it.</summary>
    public const string Audience = "carebridge-audit";

    /// <summary>The subscription of the audit context on every topic.</summary>
    public static readonly string Subscription = MessagingTopology.SubscriptionFor("audit");

    private readonly AuditServiceBus _serviceBus = new();
    private readonly TestTokenIssuer _tokens = new();
    private AuditApi? _api;

    /// <summary>Gets the PostgreSQL server.</summary>
    public PostgresFixture Postgres { get; } = new();

    /// <summary>Gets the API's database.</summary>
    public AuditDatabase Database { get; private set; } = null!;

    /// <summary>Gets the issuer of the tokens the APIs trust.</summary>
    public TestTokenIssuer Tokens => _tokens;

    /// <summary>Gets the running API's services.</summary>
    public IServiceProvider Services => Api.Services;

    private AuditApi Api => _api ?? throw new InvalidOperationException("The API is not running. Use the fixture only in [IntegrationFact] tests.");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        await Task.WhenAll(Postgres.InitializeAsync().AsTask(), _serviceBus.InitializeAsync().AsTask());

        Database = await AuditDatabase.CreateAsync(Postgres, "api", CancellationToken);
        _api = new AuditApi(Database.RuntimeConnectionString, _serviceBus.ConnectionString, _tokens);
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
        await Postgres.DisposeAsync();
        _tokens.Dispose();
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

    /// <summary>Creates an empty database on the server.</summary>
    /// <param name="prefix">The database name prefix.</param>
    /// <returns>The database.</returns>
    public Task<PostgresDatabase> CreateDatabaseAsync(string prefix) => Postgres.CreateDatabaseAsync(prefix, CancellationToken);

    /// <summary>Creates a database migrated by the real migrator, with a runtime login of its own.</summary>
    /// <param name="prefix">The database name prefix.</param>
    /// <returns>The database.</returns>
    public Task<AuditDatabase> CreateAuditDatabaseAsync(string prefix) => AuditDatabase.CreateAsync(Postgres, prefix, CancellationToken);

    /// <summary>Puts an event on its topic as the producer's Wolverine host would.</summary>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="messageId">The message (event) id; a new one by default.</param>
    /// <returns>The message id.</returns>
    public Task<Guid> SendAsync(IIntegrationEvent integrationEvent, Guid? messageId = null)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var type = integrationEvent.GetType();
        return SendJsonAsync(type, JsonSerializer.Serialize(integrationEvent, type, IntegrationEventJson.Options), messageId);
    }

    /// <summary>
    /// Puts a JSON body on the topic of an event type, with the producer's <c>Subject</c> (the versioned alias), the
    /// event id as the message id (the consumer's inbox key) and, optionally, the CloudEvents time and a traceparent.
    /// </summary>
    /// <param name="eventType">The event type the body claims to be.</param>
    /// <param name="json">The body.</param>
    /// <param name="messageId">The message id; a new one by default.</param>
    /// <param name="occurredAt">The CloudEvents time, if any.</param>
    /// <param name="traceParent">The W3C traceparent, if any.</param>
    /// <returns>The message id.</returns>
    public async Task<Guid> SendJsonAsync(Type eventType, string json, Guid? messageId = null, DateTimeOffset? occurredAt = null, string? traceParent = null)
    {
        var id = messageId ?? Guid.CreateVersion7();
        var message = new ServiceBusMessage(BinaryData.FromString(json))
        {
            MessageId = id.ToString(),
            Subject = IntegrationEventDescriptor.For(eventType).MessageTypeName,
            ContentType = "application/json",
        };
        if (occurredAt is { } time)
        {
            message.ApplicationProperties[CloudEventProperties.Time] = time.ToString("O", CultureInfo.InvariantCulture);
        }

        if (traceParent is not null)
        {
            message.ApplicationProperties["parent-id"] = traceParent;
        }

        await using var sender = _serviceBus.Client.CreateSender(MessagingTopology.TopicFor(eventType));
        await sender.SendMessageAsync(message, CancellationToken);
        return id;
    }

    /// <summary>Waits until the API has audited an event, and returns its record.</summary>
    /// <param name="eventId">The event id.</param>
    /// <returns>The record.</returns>
    public async Task<AuditRecord> WaitForRecordAsync(Guid eventId)
    {
        var found = await Eventually.ReturnsAsync(
            async cancellationToken =>
            {
                await using var db = Database.OpenRuntimeContext();
                return await db.AuditRecords.AsNoTracking().SingleOrDefaultAsync(record => record.EventId == eventId, cancellationToken);
            },
            record => record is not null,
            TimeSpan.FromSeconds(60),
            $"the audit record of event {eventId}",
            cancellationToken: CancellationToken);
        return found!;
    }

    /// <summary>Counts the records of some events.</summary>
    /// <param name="eventIds">The event ids.</param>
    /// <returns>The number of records.</returns>
    public async Task<int> CountRecordsAsync(IReadOnlyCollection<Guid> eventIds)
    {
        await using var db = Database.OpenRuntimeContext();
        return await db.AuditRecords.CountAsync(record => eventIds.Contains(record.EventId), CancellationToken);
    }

    /// <summary>The real API on the migrated database as its runtime login, consuming from the emulator.</summary>
    private sealed class AuditApi(string databaseConnectionString, string brokerConnectionString, TestTokenIssuer tokens)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseCareBridgeTestTokens(tokens, Audience);
            builder.UseSetting($"ConnectionStrings:{AuditDbContext.ConnectionName}", databaseConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", brokerConnectionString);

            // One node per database: no leader election, so the durability agents start at once.
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
        }
    }

    /// <summary>The emulator with the topic of every audited event, each with the audit subscription.</summary>
    private sealed class AuditServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig()
        {
            var config = new ServiceBusEmulatorConfig();
            foreach (var type in AuditedEvents.Types)
            {
                config.WithTopic(MessagingTopology.TopicFor(type), Subscription);
            }

            return config;
        }
    }
}

/// <summary>
/// The tests that share one <see cref="AuditIntegrationFixture"/>. One collection, so no two Wolverine hosts start in
/// parallel in one process, which Wolverine does not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class AuditIntegrationTestGroup : ICollectionFixture<AuditIntegrationFixture>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Audit.Integration";
}
