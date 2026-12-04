using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Integration.Tests.Persistence;

/// <summary>
/// Coordination.Migrator on an empty PostgreSQL database: the EF Core migrations (the task table with its unique alert
/// index) and Wolverine's message store, no seed data, and a second run that changes nothing.
/// </summary>
[Collection(CoordinationIntegrationTestGroup.Name)]
public sealed class MigratorTests(CoordinationIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesAndCreatesTheMessageStore_WithoutSeedData()
    {
        var database = await fixture.CreateDatabaseAsync("migrator");

        (await CoordinationIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await db.Tasks.CountAsync(CancellationToken)).ShouldBe(0, "tasks come from alerts and coordinators, never from a seeder");
        (await db.Appointments.CountAsync(CancellationToken)).ShouldBe(0, "appointments come from coordinators, never from a seeder");
        (await CoordinationIntegrationFixture.ScalarAsync(database,
            "select count(*) from pg_indexes where tablename = 'appointments' and indexname in ('ix_appointments_schedule', 'ix_appointments_case_id_schedule')"))
            .ShouldBe(2, "the list queries have their indexes");
        (await CoordinationIntegrationFixture.ScalarAsync(database,
            "select count(*) from pg_indexes where tablename = 'care_tasks' and indexname = 'ux_care_tasks_alert_id' and indexdef like 'CREATE UNIQUE INDEX%'"))
            .ShouldBe(1, "one task per alert is enforced by the database");
        (await CoordinationIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_outgoing_envelopes'"))
            .ShouldBe(1, "the message store holds the outbox");
        (await CoordinationIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_incoming_envelopes'"))
            .ShouldBe(1, "the message store holds the inbox");
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_rerun");
        (await CoordinationIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        (await CoordinationIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await db.Tasks.CountAsync(CancellationToken)).ShouldBe(0);
    }

    private static CoordinationDbContext Open(string connectionString)
    {
        // The provider options of the API and the migrator: PostgreSQL 18 and snake_case names.
        var options = new DbContextOptionsBuilder<CoordinationDbContext>();
        options.UseCareBridgeNpgsql(connectionString);
        return new CoordinationDbContext(options.Options);
    }
}
