using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Notifications.Api.Infrastructure.Persistence;

namespace Notifications.Migrator;

/// <summary>Registers the Notifications migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>
    /// Registers <see cref="NotificationsDbContext"/> and the migration worker: the EF Core migrations, then Wolverine's
    /// message store (docs/developer/data-access.md, section 5). No seeder: notifications are created only from alert
    /// events.
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddNotificationsMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<NotificationsDbContext>(NotificationsDbContext.ConnectionName);
        builder.AddMigrationWorker<NotificationsDbContext>()
            .AddMessageStore();

        return builder;
    }
}
