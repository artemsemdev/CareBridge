using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using SampleContext.Api.Infrastructure.Persistence;
using SampleContext.Integration.Tests.Infrastructure;

namespace SampleContext.Integration.Tests.Persistence;

/// <summary>
/// SampleContext.Migrator on an empty PostgreSQL database: the EF Core migrations, Wolverine's message store and the
/// seeders, and a second run that changes nothing.
/// </summary>
[Collection(SampleContextIntegrationTestGroup.Name)]
public sealed class MigratorTests(SampleContextIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesCreatesTheMessageStoreAndSeeds()
    {
        var database = await fixture.CreateDatabaseAsync("migrator");

        (await SampleContextIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await db.ExampleItems.CountAsync(CancellationToken)).ShouldBe(1, "the seeder adds one synthetic item");
        (await SampleContextIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_outgoing_envelopes'"))
            .ShouldBe(1, "the message store holds the outbox");
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_rerun");
        (await SampleContextIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        (await SampleContextIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.ExampleItems.CountAsync(CancellationToken)).ShouldBe(1, "the seeder is idempotent");
    }

    private static SampleContextDbContext Open(string connectionString)
    {
        // The provider options of the API and the migrator: PostgreSQL 18 and snake_case names.
        var options = new DbContextOptionsBuilder<SampleContextDbContext>();
        options.UseCareBridgeNpgsql(connectionString);
        return new SampleContextDbContext(options.Options);
    }
}
