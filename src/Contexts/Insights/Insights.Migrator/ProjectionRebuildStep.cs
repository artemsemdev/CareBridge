using CareBridge.BuildingBlocks.Data.Migrations;
using Insights.Api.Infrastructure.Persistence;
using Insights.Api.Infrastructure.Projections;
using Insights.Domain.Projections;
using Microsoft.Extensions.Options;

namespace Insights.Migrator;

/// <summary>The rebuild settings, section <c>Insights:Projections</c>.</summary>
public sealed class ProjectionRebuildOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Insights:Projections";

    /// <summary>
    /// Gets or sets a value indicating whether to rebuild the projections even when they were built by the current logic:
    /// <c>--rebuild-projections</c> on the command line, or <c>Insights__Projections__Rebuild=true</c>.
    /// </summary>
    public bool Rebuild { get; set; }
}

/// <summary>
/// Rebuilds the projections from the event archive (<see cref="ProjectionRebuilder"/>) when they were not built by the
/// current projection logic (<see cref="ProjectionVersion"/>; also on a new database, where the rebuild is empty), or
/// when the operator asks for it. Otherwise it changes nothing, as a migration step must.
/// </summary>
/// <param name="rebuilder">The rebuilder.</param>
/// <param name="options">The settings.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ProjectionRebuildStep(
    ProjectionRebuilder rebuilder,
    IOptions<ProjectionRebuildOptions> options,
    ILogger<ProjectionRebuildStep> logger) : IMigrationStep<InsightsDbContext>
{
    /// <inheritdoc />
    public async Task MigrateAsync(InsightsDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var latest = await ProjectionRebuilder.LatestAsync(context, cancellationToken);
        if (!options.Value.Rebuild && latest?.ProjectionVersion == ProjectionVersion.Current)
        {
            LogUpToDate(logger, ProjectionVersion.Current);
            return;
        }

        LogRebuilding(logger, latest?.ProjectionVersion, ProjectionVersion.Current, options.Value.Rebuild);
        await rebuilder.RebuildAsync(context, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The projections were built by the current logic (version {Version}); no rebuild.")]
    private static partial void LogUpToDate(ILogger logger, int version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rebuilding the projections: built by version {Built}, current {Current}, requested {Requested}.")]
    private static partial void LogRebuilding(ILogger logger, int? built, int current, bool requested);
}
