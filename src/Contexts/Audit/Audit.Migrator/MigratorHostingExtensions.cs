using Audit.Api.Infrastructure.Persistence;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;

namespace Audit.Migrator;

/// <summary>Registers the Audit migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>
    /// Registers <see cref="AuditDbContext"/> and the migration worker: the EF Core migrations (the audit table, the
    /// writer role and its read-and-insert grants), then Wolverine's message store, then the rest of the append-only
    /// access: the writer role's rights on Wolverine's tables and the API's runtime login (<see cref="AppendOnlyRolesMigrationStep"/>).
    /// No seeders: the audit log holds only what the other contexts publish.
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddAuditMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<AuditDbContext>(AuditDbContext.ConnectionName);
        builder.Services.AddOptions<AuditDatabaseOptions>().BindConfiguration(AppendOnlyAccess.SectionName);
        builder.AddMigrationWorker<AuditDbContext>()
            .AddMessageStore()
            .AddMigrationStep<AppendOnlyRolesMigrationStep>();

        return builder;
    }
}
