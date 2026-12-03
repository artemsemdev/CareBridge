using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Monitoring.Api.Infrastructure.Persistence;

namespace Monitoring.Migrator;

/// <summary>Registers the Monitoring migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>
    /// Registers <see cref="MonitoringDbContext"/> and the migration worker: the EF Core migrations, then Wolverine's
    /// message store, then the seeders (docs/developer/data-access.md, section 5).
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddMonitoringMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<MonitoringDbContext>(MonitoringDbContext.ConnectionName);

        // The seeder counts its week of readings back from today.
        builder.Services.TryAddSingleton(TimeProvider.System);

        builder.AddMigrationWorker<MonitoringDbContext>()
            .AddMessageStore()

            // A synthetic week of home readings (ADR-010), once, into an empty database.
            .AddSeeder<DemoObservationSeeder>();

        return builder;
    }
}
