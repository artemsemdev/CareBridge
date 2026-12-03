using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Coordination.Api.Infrastructure.Persistence;

namespace Coordination.Migrator;

/// <summary>Registers the Coordination migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>
    /// Registers <see cref="CoordinationDbContext"/> and the migration worker: the EF Core migrations, then Wolverine's
    /// message store (docs/developer/data-access.md, section 5). No seeder: tasks come from alerts and coordinators, so a
    /// fresh database starts with an empty work queue, and the demo's alerts fill it (#77).
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddCoordinationMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<CoordinationDbContext>(CoordinationDbContext.ConnectionName);
        builder.AddMigrationWorker<CoordinationDbContext>()
            .AddMessageStore();

        return builder;
    }
}
