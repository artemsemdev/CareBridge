using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;
using SampleContext.Api.Infrastructure.Persistence;

namespace SampleContext.Migrator;

/// <summary>Registers the SampleContext migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>
    /// Registers <see cref="SampleContextDbContext"/> and the migration worker: the EF Core migrations, then Wolverine's
    /// message store, then the seeders (docs/developer/data-access.md, section 5).
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddSampleContextMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<SampleContextDbContext>(SampleContextDbContext.ConnectionName);
        builder.AddMigrationWorker<SampleContextDbContext>()
            .AddMessageStore()

            // Optional: synthetic seed data (ADR-010). Remove this line and ExampleItemSeeder if the context needs none.
            .AddSeeder<ExampleItemSeeder>();

        return builder;
    }
}
