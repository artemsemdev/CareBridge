using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using CareBridge.BuildingBlocks.Contracts;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Coordination.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Monitoring.Contracts;
using Notifications.Api.Infrastructure.Email;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Contracts;
using Notifications.Migrator;
using Npgsql;
using Testcontainers.Mailpit;

namespace Notifications.Integration.Tests.Infrastructure;

/// <summary>
/// The real Notifications API against real infrastructure: PostgreSQL 18 (migrated by the real migrator), the Service
/// Bus emulator, with monitoring's alert topics and coordination's appointment-missed subscribed by <c>notifications</c>
/// and a tap subscription on every topic the tests read, and Mailpit (the SMTP server of run mode), read through its HTTP API. Every test is
/// <c>[IntegrationFact]</c>.
/// </summary>
public sealed class NotificationsIntegrationFixture : IAsyncLifetime
{
    /// <summary>The subscription the tests read published events from.</summary>
    public const string TapSubscription = "test-tap";

    /// <summary>The context's own subscription: the context name (MessagingTopology.SubscriptionFor).</summary>
    public const string ContextSubscription = "notifications";

    /// <summary>The audience the context accepts.</summary>
    public const string Audience = "carebridge-notifications";

    /// <summary>The Mailpit image, the version the AppHost runs (CommunityToolkit.Aspire.Hosting.MailPit).</summary>
    public const string MailpitImage = "axllent/mailpit:v1.31.2";

    // Mailpit's SMTP port in the container.
    private const int MailpitSmtpPort = 1025;

    private readonly PostgresFixture _postgres = new();
    private readonly NotificationsServiceBus _serviceBus = new();
    private readonly MailpitContainer _mailpit = new MailpitBuilder(MailpitImage).Build();
    private readonly TestTokenIssuer _tokens = new();
    private readonly HttpClient _mailpitApi = new();
    private NotificationsApi? _api;

    public static string AlertRaisedTopic => MessagingTopology.TopicFor<AlertRaised>();

    public static string AlertEscalatedTopic => MessagingTopology.TopicFor<AlertEscalated>();

    public static string AppointmentMissedTopic => MessagingTopology.TopicFor<AppointmentMissed>();

    public static string NotificationSentTopic => MessagingTopology.TopicFor<NotificationSent>();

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

        await Task.WhenAll(_postgres.InitializeAsync().AsTask(), _serviceBus.InitializeAsync().AsTask(), _mailpit.StartAsync(CancellationToken));
        _mailpitApi.BaseAddress = new Uri(_mailpit.GetWebAddress());

        Database = await _postgres.CreateDatabaseAsync("api", CancellationToken);
        (await MigrateAsync(Database.ConnectionString, CancellationToken)).ShouldBe(0, "the migrator exits with 0");
        var smtp = $"Endpoint=smtp://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(MailpitSmtpPort)}";
        _api = new NotificationsApi(Database.ConnectionString, _serviceBus.ConnectionString, smtp, _tokens);
        _api.StartServer();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        _mailpitApi.Dispose();
        await _mailpit.DisposeAsync();
        await _serviceBus.DisposeAsync();
        await _postgres.DisposeAsync();
        _tokens.Dispose();
    }

    /// <summary>Creates a client of the API as <paramref name="persona"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = (_api ?? throw new InvalidOperationException("The API is not running. Use the fixture only in [IntegrationFact] tests.")).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <summary>Creates an empty database on the fixture's server.</summary>
    /// <param name="prefix">The database name's prefix.</param>
    /// <returns>The database.</returns>
    public Task<PostgresDatabase> CreateDatabaseAsync(string prefix) => _postgres.CreateDatabaseAsync(prefix, CancellationToken);

    /// <summary>Runs the real migrator against a database.</summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The migrator's exit code.</returns>
    public static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Development,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{NotificationsDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddNotificationsMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <summary>Runs a scalar count against a database.</summary>
    /// <param name="database">The database.</param>
    /// <param name="sql">The query.</param>
    /// <returns>The count.</returns>
    public static async Task<long> ScalarAsync(PostgresDatabase database, string sql)
    {
        ArgumentNullException.ThrowIfNull(database);

        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(CancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Searches Mailpit's inbox (<c>GET /api/v1/search</c>) and returns the summaries of the matching messages. Mailpit's
    /// search covers the subject, so a case id finds the messages of that case.
    /// </summary>
    /// <param name="query">The search, for example a case id.</param>
    /// <returns>The messages' summaries: <c>ID</c>, <c>Subject</c>, <c>To</c>, <c>From</c>.</returns>
    public async Task<IReadOnlyList<JsonElement>> SearchMailpitAsync(string query)
    {
        using var response = await _mailpitApi.GetAsync($"/api/v1/search?query={Uri.EscapeDataString(query)}", CancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken);
        return [.. result.GetProperty("messages").EnumerateArray()];
    }

    /// <summary>Reads one message from Mailpit (<c>GET /api/v1/message/{id}</c>): its text, addresses and subject.</summary>
    /// <param name="id">Mailpit's id of the message.</param>
    /// <returns>The message.</returns>
    public async Task<JsonElement> ReadMailpitMessageAsync(string id) =>
        await _mailpitApi.GetFromJsonAsync<JsonElement>($"/api/v1/message/{Uri.EscapeDataString(id)}", CancellationToken);

    /// <summary>Reads the headers of one message from Mailpit (<c>GET /api/v1/message/{id}/headers</c>).</summary>
    /// <param name="id">Mailpit's id of the message.</param>
    /// <returns>The headers, each with its values.</returns>
    public async Task<JsonElement> ReadMailpitHeadersAsync(string id) =>
        await _mailpitApi.GetFromJsonAsync<JsonElement>($"/api/v1/message/{Uri.EscapeDataString(id)}/headers", CancellationToken);

    /// <summary>Reads the tap subscription of a topic until a message mentions <paramref name="id"/>.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="id">The id to find in a message body.</param>
    /// <param name="timeout">The longest time to wait.</param>
    /// <returns>The message.</returns>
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

    /// <summary>Counts the messages on the tap subscription that mention <paramref name="id"/>, until the topic is quiet.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="id">The id.</param>
    /// <param name="quietPeriod">How long no message must arrive.</param>
    /// <returns>The count.</returns>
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

    /// <summary>Publishes an event as its producer would: the CareBridge JSON, the message type name as Subject.</summary>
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

    private sealed class NotificationsApi(string databaseConnectionString, string brokerConnectionString, string smtpConnectionString, TestTokenIssuer tokens)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseCareBridgeTestTokens(tokens, Audience);
            builder.UseSetting($"ConnectionStrings:{NotificationsDbContext.ConnectionName}", databaseConnectionString);
            builder.UseSetting("ConnectionStrings:messaging", brokerConnectionString);
            builder.UseSetting($"ConnectionStrings:{EmailOptions.SmtpConnectionName}", smtpConnectionString);

            // One node per database: no leader election, so the durability agents start at once.
            builder.UseSetting("Messaging:Durability", "Solo");
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
        }
    }

    private sealed class NotificationsServiceBus : ServiceBusEmulatorFixture
    {
        protected override ServiceBusEmulatorConfig CreateConfig() =>
            new ServiceBusEmulatorConfig()
                .WithTopic(AlertRaisedTopic, ContextSubscription, TapSubscription)
                .WithTopic(AlertEscalatedTopic, ContextSubscription, TapSubscription)
                .WithTopic(AppointmentMissedTopic, ContextSubscription, TapSubscription)
                .WithTopic(NotificationSentTopic, TapSubscription);
    }
}

/// <summary>The integration tests that share one <see cref="NotificationsIntegrationFixture"/>.</summary>
[CollectionDefinition(Name)]
public sealed class NotificationsIntegrationTestGroup : ICollectionFixture<NotificationsIntegrationFixture>
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Notifications.Integration";
}
