using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;
using CareManagement.Api.Infrastructure.Persistence;
using CareManagement.Domain.Templates;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CareManagement.Migrator;

/// <summary>Registers the CareManagement migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>
    /// Registers <see cref="CareManagementDbContext"/> and the migration worker: the EF Core migrations, then Wolverine's
    /// message store, then the seeders (docs/developer/data-access.md, section 5).
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddCareManagementMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<CareManagementDbContext>(CareManagementDbContext.ConnectionName);

        // The seeder opens its cases through intake, which selects the care-plan template from the catalog as the API does.
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(CarePlanTemplateCatalog.LoadEmbedded());

        builder.AddMigrationWorker<CareManagementDbContext>()
            .AddMessageStore()

            // A synthetic demo caseload (ADR-010), once, into an empty database.
            .AddSeeder<DemoCaseSeeder>();

        return builder;
    }
}
