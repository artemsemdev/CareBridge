using System.Net.Http.Headers;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Notifications.Api.Infrastructure.Email;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Migrator;
using Wolverine;

// One PostgreSQL 18 container for the whole assembly; every factory creates its own empty database.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Notifications.Api.Tests.Infrastructure;

/// <summary>
/// The real Notifications API on a fresh PostgreSQL database that the real migrator has migrated (EF Core migrations and
/// Wolverine's message store). Wolverine's external transports are stubbed: an event is committed to the outbox with the
/// notifications and then handed to a stub instead of Service Bus, and the e-mail provider is the recording
/// <see cref="FakeEmailSender"/>. Notifications.Integration.Tests covers the broker and Mailpit. Share it through
/// <see cref="NotificationsApiTestGroup"/> in <c>[IntegrationFact]</c> tests.
/// </summary>
/// <remarks>
/// Every endpoint requires a token (ADR-018): the API trusts the factory's <see cref="Tokens"/> issuer, through the real
/// JwtBearer handler, and <see cref="CreateClient(Persona)"/> signs requests in as a persona. The routing is the default
/// of <c>appsettings.json</c>: the four demo personas.
/// </remarks>
/// <param name="postgres">The assembly's PostgreSQL server.</param>
public sealed class NotificationsApiFactory(PostgresFixture postgres) : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>
    /// The audience the context accepts: <c>carebridge-{context}</c>, as the AppHost's <c>WithCareBridgeIdentity</c> passes
    /// it (infra/keycloak/carebridge-realm.json has it).
    /// </summary>
    public const string Audience = "carebridge-notifications";

    // Never opened: the Service Bus transport is stubbed (DisableAllExternalWolverineTransports).
    private const string StubbedBroker = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";

    // Never opened: the e-mail provider is the FakeEmailSender.
    private const string StubbedSmtp = "Endpoint=smtp://localhost:1";

    private PostgresDatabase? _database;

    /// <summary>Gets the API's database, for the tests that check what was stored.</summary>
    public PostgresDatabase Database => _database ?? throw new InvalidOperationException(
        "The database is not ready. Use it only in [IntegrationFact] tests, which are skipped without Docker.");

    /// <summary>Gets the e-mail provider of the API: it records every message, and refuses those of the failing cases.</summary>
    public FakeEmailSender Email { get; } = new();

    /// <summary>Gets the issuer of the tokens the API trusts.</summary>
    public TestTokenIssuer Tokens { get; } = new();

    /// <summary>Creates a client that calls the API as <paramref name="persona"/>, with a token for <see cref="Audience"/>.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The client.</returns>
    public HttpClient CreateClient(Persona persona)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Tokens.CreateToken(persona, Audience));
        return client;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!DockerAvailability.ShouldRun)
        {
            return;
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        _database = await postgres.CreateDatabaseAsync("api", cancellationToken);
        (await MigrateAsync(_database.ConnectionString, cancellationToken)).ShouldBe(0, "the migrator exits with 0");
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Tokens.Dispose();
    }

    /// <summary>Runs the real migrator against a database, as the AppHost's migrator resource does.</summary>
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

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var database = _database ?? throw new InvalidOperationException(
            "The database is not ready. Use the factory only in [IntegrationFact] tests, which are skipped without Docker.");

        builder.UseCareBridgeTestTokens(Tokens, Audience);
        builder.UseSetting($"ConnectionStrings:{NotificationsDbContext.ConnectionName}", database.ConnectionString);
        builder.UseSetting("ConnectionStrings:messaging", StubbedBroker);
        builder.UseSetting($"ConnectionStrings:{EmailOptions.SmtpConnectionName}", StubbedSmtp);

        // One node per database: no leader election, so the durability agents start at once.
        builder.UseSetting("Messaging:Durability", "Solo");
        builder.ConfigureServices(services =>
        {
            services.DisableAllExternalWolverineTransports();
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(Email));
        });
    }
}

/// <summary>
/// The tests that share one <see cref="NotificationsApiFactory"/> and one <see cref="NotificationsAuthorizationFactory"/>:
/// one host of each for all of them, and no two Wolverine hosts starting in parallel in one process, which Wolverine does
/// not support. The tests of the collection run one after another, so a test may count a persona's inbox before and after.
/// </summary>
[CollectionDefinition(Name)]
public sealed class NotificationsApiTestGroup : ICollectionFixture<NotificationsApiFactory>, ICollectionFixture<NotificationsAuthorizationFactory>
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Notifications.Api";
}
