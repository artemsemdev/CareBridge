using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Infrastructure.Persistence;

/// <summary>
/// The projection tables, as the live database and the rebuild's shadow schema both have them: what
/// <see cref="Projections.ProjectionWriter"/> writes to.
/// </summary>
internal interface IProjectionTables
{
    /// <summary>Gets <c>case_timeline</c>.</summary>
    DbSet<TimelineEntry> Timeline { get; }

    /// <summary>Gets <c>case_state</c>.</summary>
    DbSet<CaseState> Cases { get; }

    /// <summary>Gets <c>alert_state</c>.</summary>
    DbSet<AlertState> Alerts { get; }

    /// <summary>Gets <c>task_state</c>.</summary>
    DbSet<TaskState> Tasks { get; }

    /// <summary>Gets <c>milestone_state</c>.</summary>
    DbSet<MilestoneState> Milestones { get; }

    /// <summary>Gets <c>appointment_state</c>.</summary>
    DbSet<AppointmentState> Appointments { get; }

    /// <summary>Gets <c>alert_stats_daily</c>.</summary>
    DbSet<AlertDayStats> AlertDays { get; }
}

/// <summary>
/// The Insights database (PostgreSQL 18, one database per context): the event archive, the projections built from it, the
/// rebuild log, and Wolverine's inbox and outbox tables (docs/developer/data-access.md and docs/developer/messaging.md).
/// Insights never reads another context's database: everything it shows comes from the integration events it consumed.
/// </summary>
/// <remarks>
/// Public so that Insights.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/Insights/Insights.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </remarks>
/// <param name="options">The options.</param>
public sealed class InsightsDbContext(DbContextOptions<InsightsDbContext> options) : DbContext(options), IProjectionTables
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("insights", ...)</c>).</summary>
    public const string ConnectionName = "insights-db";

    /// <inheritdoc />
    public DbSet<TimelineEntry> Timeline => Set<TimelineEntry>();

    /// <inheritdoc />
    public DbSet<CaseState> Cases => Set<CaseState>();

    /// <inheritdoc />
    public DbSet<AlertState> Alerts => Set<AlertState>();

    /// <inheritdoc />
    public DbSet<TaskState> Tasks => Set<TaskState>();

    /// <inheritdoc />
    public DbSet<MilestoneState> Milestones => Set<MilestoneState>();

    /// <inheritdoc />
    public DbSet<AppointmentState> Appointments => Set<AppointmentState>();

    /// <inheritdoc />
    public DbSet<AlertDayStats> AlertDays => Set<AlertDayStats>();

    /// <summary>Gets <c>event_archive</c>.</summary>
    internal DbSet<ArchivedEventRecord> EventArchive => Set<ArchivedEventRecord>();

    /// <summary>Gets <c>projection_rebuilds</c>.</summary>
    internal DbSet<ProjectionRebuildRecord> ProjectionRebuilds => Set<ProjectionRebuildRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ProjectionModel.Configure(modelBuilder);
        ArchiveModel.Configure(modelBuilder);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="InsightsDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class InsightsDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<InsightsDbContext>
{
    /// <inheritdoc />
    protected override InsightsDbContext CreateDbContext(DbContextOptions<InsightsDbContext> options) => new(options);
}
