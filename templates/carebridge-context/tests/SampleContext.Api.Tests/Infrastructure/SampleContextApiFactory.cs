using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Migrator;
using Wolverine;

// One PostgreSQL 18 container for the whole assembly; every factory creates its own empty database.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace SampleContext.Api.Tests.Infrastructure;

/// <summary>
/// The real SampleContext API on a fresh PostgreSQL database that the real migrator has migrated (EF Core migrations,
/// Wolverine's message store, seeders). Wolverine's external transports are stubbed: an event is committed to the outbox
/// with the business row and then handed to a stub instead of Service Bus. SampleContext.Integration.Tests covers the
/// broker. Share it through <see cref="SampleContextApiTestGroup"/> in <c>[IntegrationFact]</c> tests.
/// </summary>
/// <param name="postgres">The assembly's PostgreSQL server.</param>
public sealed class SampleContextApiFactory(PostgresFixture postgres) : WebApplicationFactory<Program>, IAsyncLifetime
{
    // Never opened: the Service Bus transport is stubbed (DisableAllExternalWolverineTransports).
    private const string StubbedBroker = "Endpoint=sb://localhost;SharedAccessKeyName=unused;SharedAccessKey=unused;UseDevelopmentEmulator=true";

    private PostgresDatabase? _database;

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

    /// <summary>Runs the real migration worker (SampleContext.Migrator) against a database.</summary>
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
            [$"ConnectionStrings:{SampleContextDbContext.ConnectionName}"] = connectionString,
        });
        builder.AddSampleContextMigrator();

        using var host = builder.Build();
        return await host.RunMigrationWorkerAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var database = _database ?? throw new InvalidOperationException(
            "The database is not ready. Use the factory only in [IntegrationFact] tests, which are skipped without Docker.");

        builder.UseSetting($"ConnectionStrings:{SampleContextDbContext.ConnectionName}", database.ConnectionString);
        builder.UseSetting("ConnectionStrings:messaging", StubbedBroker);

        // One node per database: no leader election, so the durability agents start at once.
        builder.UseSetting("Messaging:Durability", "Solo");
        builder.ConfigureServices(services => services.DisableAllExternalWolverineTransports());
    }
}

/// <summary>
/// The tests that share one <see cref="SampleContextApiFactory"/>: one host for all of them, and no two Wolverine hosts
/// starting in parallel in one process, which Wolverine does not support.
/// </summary>
[CollectionDefinition(Name)]
public sealed class SampleContextApiTestGroup : ICollectionFixture<SampleContextApiFactory>
{
    /// <summary>The collection name.</summary>
    public const string Name = "SampleContext.Api";
}
