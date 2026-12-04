using System.Data.Common;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Auditing;
using Insights.Api.Infrastructure.Persistence;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// The projection tables in the rebuild's shadow schema, <see cref="Schema"/>: the same model as the live tables
/// (<see cref="ProjectionModel"/> with the CareBridge conventions), so the tables it creates are the live tables' exact
/// twins, ready to be moved into <c>public</c> by the swap. It shares the live context's connection, and so its
/// transaction.
/// </summary>
/// <param name="options">The options.</param>
internal sealed class ShadowProjectionDbContext(DbContextOptions<ShadowProjectionDbContext> options) : DbContext(options), IProjectionTables
{
    /// <summary>The schema the rebuild fills.</summary>
    public const string Schema = "insights_rebuild";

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

    /// <summary>Creates a shadow context on the live context's connection.</summary>
    /// <param name="connection">The live context's connection.</param>
    /// <param name="clock">The clock of the audit columns.</param>
    /// <returns>The context.</returns>
    public static ShadowProjectionDbContext Create(DbConnection connection, TimeProvider clock)
    {
        var options = new DbContextOptionsBuilder<ShadowProjectionDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.SetPostgresVersion(CareBridgeNpgsqlOptionsExtensions.PostgresMajorVersion, 0))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new AuditingSaveChangesInterceptor(clock))
            .Options;
        return new ShadowProjectionDbContext(options);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        ProjectionModel.Configure(modelBuilder);
        modelBuilder.ApplyCareBridgeConventions();
    }
}
