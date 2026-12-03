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
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.RaiseAlerts;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Migrator;
using Wolverine;

// One PostgreSQL 18 container for the whole assembly; every factory creates its own empty database.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Monitoring.Api.Tests.Infrastructure;

/// <summary>
/// The real Monitoring API on a fresh PostgreSQL database that the real migrator has migrated (EF Core migrations,
/// Wolverine's message store, seeders). Wolverine's external transports are stubbed: an event is committed to the outbox
/// with the business row and then handed to a stub instead of Service Bus. Monitoring.Integration.Tests covers the
/// broker. Share it through <see cref="MonitoringApiTestGroup"/> in <c>[IntegrationFact]</c> tests.
/// </summary>
/// <remarks>
/// Every endpoint requires a token (ADR-018): the API trusts the factory's <see cref="Tokens"/> issuer, through the real
/// JwtBearer handler, and <see cref="CreateClient(Persona)"/> signs requests in as a persona.
/// </remarks>
/// <param name="postgres">The assembly's PostgreSQL server.</param>
public sealed class MonitoringApiFactory(PostgresFixture postgres) : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Never opened: the Service Bus transport is stubbed (DisableAllExternalWolverineTransports).
    private const string StubbedBroker = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";

    /// <summary>
    /// The audience the context accepts: <c>carebridge-{context}</c>, as the AppHost's <c>WithCareBridgeIdentity</c> passes
    /// it. Add the audience to infra/keycloak/carebridge-realm.json when the context joins the AppHost.
    /// </summary>
    public const string Audience = "carebridge-monitoring";

    private PostgresDatabase? _database;

    /// <summary>Gets the API's database, for the tests that check what was stored.</summary>
    public PostgresDatabase Database => _database ?? throw new InvalidOperationException(
        "The database is not ready. Use it only in [IntegrationFact] tests, which are skipped without Docker.");

    /// <summary>Gets the rule hits the API's evaluation handed to its port (#70), by case.</summary>
    public RecordedRuleHits RuleHits { get; } = new();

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

    /// <summary>Runs the real migration worker (Monitoring.Migrator) against a database.</summary>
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

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var database = _database ?? throw new InvalidOperationException(
            "The database is not ready. Use the factory only in [IntegrationFact] tests, which are skipped without Docker.");

        builder.UseCareBridgeTestTokens(Tokens, Audience);
        builder.UseSetting($"ConnectionStrings:{MonitoringDbContext.ConnectionName}", database.ConnectionString);
        builder.UseSetting("ConnectionStrings:messaging", StubbedBroker);

        // One node per database: no leader election, so the durability agents start at once.
        builder.UseSetting("Messaging:Durability", "Solo");
        builder.ConfigureServices(services =>
        {
            services.DisableAllExternalWolverineTransports();

            // The rule hits reach the production port (log, metric, alerts) and then RuleHits, for the tests to wait on.
            services.AddSingleton(RuleHits);
            services.AddScoped<RuleHitAlerting>();
            services.Replace(ServiceDescriptor.Scoped<IRuleHitHandler, RecordingRuleHitHandler>());
        });
    }
}

/// <summary>
/// The tests that share one <see cref="MonitoringApiFactory"/> and one <see cref="MonitoringAuthorizationFactory"/>:
/// one host of each for all of them, and no two Wolverine hosts starting in parallel in one process, which Wolverine does
/// not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class MonitoringApiTestGroup : ICollectionFixture<MonitoringApiFactory>, ICollectionFixture<MonitoringAuthorizationFactory>
{
    /// <summary>The collection name.</summary>
    public const string Name = "Monitoring.Api";
}
