using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Insights.Migrator;

/// <summary>Registers the Insights migration worker. <c>Program.cs</c> calls it, and so do the tests.</summary>
public static class MigratorHostingExtensions
{
    /// <summary>The command-line switch that forces a rebuild of the projections.</summary>
    public const string RebuildSwitch = "--rebuild-projections";

    /// <summary>
    /// Registers <see cref="InsightsDbContext"/> and the migration worker: the EF Core migrations, then Wolverine's
    /// message store, then the projection rebuild when the projections are not up to date or a rebuild is asked for
    /// (docs/developer/data-access.md, section 5). Insights has no seeders: everything it holds comes from consumed
    /// events.
    /// </summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddInsightsMigrator(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddCareBridgeDbContext<InsightsDbContext>(InsightsDbContext.ConnectionName);
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new DatabasePrecisionTimeProvider(TimeProvider.System)));
        builder.Services.AddOptions<ProjectionRebuildOptions>().BindConfiguration(ProjectionRebuildOptions.SectionName);
        builder.Services.AddScoped<ProjectionRebuilder>();
        builder.AddMigrationWorker<InsightsDbContext>()
            .AddMessageStore()
            .AddMigrationStep<ProjectionRebuildStep>();

        return builder;
    }

    /// <summary>Turns the <see cref="RebuildSwitch"/> switch into <c>Insights:Projections:Rebuild=true</c>.</summary>
    /// <param name="builder">The migrator's host builder.</param>
    /// <param name="args">The command line.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IHostApplicationBuilder AddRebuildSwitch(this IHostApplicationBuilder builder, IReadOnlyCollection<string> args)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Contains(RebuildSwitch, StringComparer.Ordinal))
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ProjectionRebuildOptions.SectionName}:{nameof(ProjectionRebuildOptions.Rebuild)}"] = "true",
            });
        }

        return builder;
    }
}
