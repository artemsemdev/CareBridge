using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Monitoring.Api.Infrastructure.Persistence;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Integration.Tests.Infrastructure;

namespace Monitoring.Integration.Tests.Persistence;

/// <summary>
/// Monitoring.Migrator on an empty PostgreSQL database: the EF Core migrations, Wolverine's message store and the
/// seeders, and a second run that changes nothing.
/// </summary>
[Collection(MonitoringIntegrationTestGroup.Name)]
public sealed class MigratorTests(MonitoringIntegrationFixture fixture)
{
    /// <summary>A week of readings: heart failure 7 per day, COPD 4, diabetes 3.</summary>
    private const int DemoReadings = 98;

    /// <summary>The fixed synthetic case id of the heart-failure demo patient, PT-900001.</summary>
    private static readonly Guid HeartFailureCase = Guid.Parse("0190d000-0000-7000-8000-000000900001");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesCreatesTheMessageStoreAndSeeds()
    {
        var database = await fixture.CreateDatabaseAsync("migrator");

        (await MonitoringIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await db.Observations.CountAsync(CancellationToken)).ShouldBe(DemoReadings, "the seeder adds a synthetic week of readings");
        var byCase = await db.Observations
            .GroupBy(observation => observation.CaseId)
            .Select(group => new { CaseId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.CaseId, group => group.Count, CancellationToken);
        byCase.Count.ShouldBe(3);
        byCase[HeartFailureCase].ShouldBe(49);
        byCase[Guid.Parse("0190d000-0000-7000-8000-000000900002")].ShouldBe(28);
        byCase[Guid.Parse("0190d000-0000-7000-8000-000000900004")].ShouldBe(21);
        (await MonitoringIntegrationFixture.ScalarAsync(database, "select count(*) from observations where effective_at > now()"))
            .ShouldBe(0, "no seeded reading is in the future");
        (await MonitoringIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_outgoing_envelopes'"))
            .ShouldBe(1, "the message store holds the outbox");
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_rerun");
        (await MonitoringIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        (await MonitoringIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Observations.CountAsync(CancellationToken)).ShouldBe(DemoReadings, "the seeder is idempotent");
    }

    [IntegrationFact]
    public async Task Migrator_SeedsAHeartFailureWeightGainThatTheWeightGainRuleFinds()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_weights");
        (await MonitoringIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        var weights = (await db.Observations
                .Where(observation => observation.CaseId == HeartFailureCase && observation.Type == ObservationType.BodyWeight)
                .ToListAsync(CancellationToken))
            .OrderBy(observation => observation.EffectiveAt)
            .ToList();

        // The pattern the demo shows (#70): 2.2 kg within 48 hours on each of the last two days.
        weights.Count.ShouldBe(7);
        var hits = RuleCatalog.LoadEmbedded().Evaluate(weights, weights, DateTimeOffset.UtcNow);
        hits.ShouldAllBe(hit => hit.Rule.Id == "trend.weight-gain" && hit.Severity == Severity.High);
        hits.Select(hit => hit.ObservationId).ShouldBe([weights[5].Id, weights[6].Id], ignoreOrder: true);
    }

    private static MonitoringDbContext Open(string connectionString)
    {
        // The provider options of the API and the migrator: PostgreSQL 18 and snake_case names.
        var options = new DbContextOptionsBuilder<MonitoringDbContext>();
        options.UseCareBridgeNpgsql(connectionString);
        return new MonitoringDbContext(options.Options);
    }
}
