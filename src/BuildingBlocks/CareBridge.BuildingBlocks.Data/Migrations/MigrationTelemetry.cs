using System.Diagnostics;

namespace CareBridge.BuildingBlocks.Data.Migrations;

/// <summary>Tracing for the migration worker. The source is registered with OpenTelemetry by the worker.</summary>
public static class MigrationTelemetry
{
    /// <summary>The <see cref="ActivitySource"/> name: one <c>migrate</c> span per context and one <c>seed</c> span per seeder.</summary>
    public const string ActivitySourceName = "CareBridge.BuildingBlocks.Data.Migrations";

    internal const string ContextTag = "carebridge.db_context";
    internal const string PendingMigrationsTag = "carebridge.migrations.pending";
    internal const string SeederTag = "carebridge.seeder";
    internal const string StepTag = "carebridge.migration_step";

    internal static readonly ActivitySource Source = new(ActivitySourceName);
}
