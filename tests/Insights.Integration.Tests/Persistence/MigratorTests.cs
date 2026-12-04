using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Api.Infrastructure.Projections;
using Insights.Domain.Projections;
using Insights.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Insights.Integration.Tests.Persistence;

/// <summary>
/// Insights.Migrator on an empty PostgreSQL database: the EF Core migrations, Wolverine's message store and the first,
/// empty rebuild that records the projection version; and a second run that changes nothing.
/// </summary>
[Collection(InsightsIntegrationTestGroup.Name)]
public sealed class MigratorTests(InsightsIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesCreatesTheMessageStore_AndRecordsTheProjectionVersion()
    {
        var database = await fixture.CreateDatabaseAsync("migrator");

        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = InsightsIntegrationFixture.Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await InsightsIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_incoming_envelopes'"))
            .ShouldBe(1, "the message store holds the durable inbox");
        var run = (await ProjectionRebuilder.LatestAsync(db, CancellationToken)).ShouldNotBeNull();
        run.ProjectionVersion.ShouldBe(ProjectionVersion.Current);
        run.ReplayedEvents.ShouldBe(0);
        (await InsightsIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.schemata where schema_name in ('insights_rebuild', 'insights_retired')"))
            .ShouldBe(0, "the rebuild leaves no schema behind");
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_rerun");
        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = InsightsIntegrationFixture.Open(database.ConnectionString);
        (await db.ProjectionRebuilds.CountAsync(CancellationToken)).ShouldBe(1, "the projections are up to date: no second rebuild");
    }
}
