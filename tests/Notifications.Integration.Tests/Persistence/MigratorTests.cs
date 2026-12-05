using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Testing.Categories;
using Microsoft.EntityFrameworkCore;
using Notifications.Api.Infrastructure.Persistence;
using Notifications.Integration.Tests.Infrastructure;

namespace Notifications.Integration.Tests.Persistence;

/// <summary>
/// Notifications.Migrator on an empty PostgreSQL database: the EF Core migrations and Wolverine's message store, no
/// seed data, and a second run that changes nothing.
/// </summary>
[Collection(NotificationsIntegrationTestGroup.Name)]
public sealed class MigratorTests(NotificationsIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Migrator_OnEmptyDatabase_MigratesAndCreatesTheMessageStore_WithoutSeeding()
    {
        var database = await fixture.CreateDatabaseAsync("migrator");

        (await NotificationsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await db.Notifications.CountAsync(CancellationToken)).ShouldBe(0, "notifications are created only from alert events");
        (await NotificationsIntegrationFixture.ScalarAsync(database,
            "select count(*) from pg_indexes where tablename = 'notifications' and indexname in "
            + "('ux_notifications_source_recipient_channel', 'ix_notifications_inbox', 'ix_notifications_unread')"))
            .ShouldBe(3, "the unique and the inbox indexes exist");
        (await NotificationsIntegrationFixture.ScalarAsync(database,
            "select count(*) from pg_indexes where indexname = 'ux_notifications_source_recipient_channel' "
            + "and indexdef like '%(kind, source_id, recipient_key, channel)%'"))
            .ShouldBe(1, "a notification's source is the alert or the appointment (#269)");
        (await NotificationsIntegrationFixture.ScalarAsync(database,
            "select count(*) from information_schema.tables where table_schema = 'wolverine' and table_name = 'wolverine_outgoing_envelopes'"))
            .ShouldBe(1, "the message store holds the outbox");
    }

    [IntegrationFact]
    public async Task Migrator_RunTwice_ChangesNothing()
    {
        var database = await fixture.CreateDatabaseAsync("migrator_rerun");
        (await NotificationsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        (await NotificationsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = Open(database.ConnectionString);
        (await db.Database.GetAppliedMigrationsAsync(CancellationToken)).ShouldBe(db.Database.GetMigrations(), "each migration applied once, in order");
        (await db.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
    }

    private static NotificationsDbContext Open(string connectionString)
    {
        // The provider options of the API and the migrator: PostgreSQL 18 and snake_case names.
        var options = new DbContextOptionsBuilder<NotificationsDbContext>();
        options.UseCareBridgeNpgsql(connectionString);
        return new NotificationsDbContext(options.Options);
    }
}
