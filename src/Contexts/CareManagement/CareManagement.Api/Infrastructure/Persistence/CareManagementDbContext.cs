using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using Microsoft.EntityFrameworkCore;

namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>
/// The CareManagement database (PostgreSQL 18, one database per context): the <see cref="Case"/> and
/// <see cref="CarePlan"/> aggregates plus Wolverine's outbox and inbox tables, so business rows and integration events
/// are saved in one transaction (docs/developer/data-access.md and docs/developer/messaging.md).
/// </summary>
/// <remarks>
/// Public so that CareManagement.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/CareManagement/CareManagement.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </remarks>
/// <param name="options">The options.</param>
public sealed class CareManagementDbContext(DbContextOptions<CareManagementDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("care-management", ...)</c>).</summary>
    public const string ConnectionName = "care-management-db";

    /// <summary>Gets the cases.</summary>
    public DbSet<Case> Cases => Set<Case>();

    /// <summary>
    /// Gets the care plans. Load a plan with its milestones in template order through
    /// <see cref="CareManagementQueries.CarePlansWithMilestones"/>.
    /// </summary>
    public DbSet<CarePlan> CarePlans => Set<CarePlan>();

    /// <inheritdoc />
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        MilestoneConfiguration.NumberNewMilestones(this);
        CarePlanConfiguration.VersionPlansWithChangedMilestones(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        MilestoneConfiguration.NumberNewMilestones(this);
        CarePlanConfiguration.VersionPlansWithChangedMilestones(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The entity mappings in Infrastructure/Persistence (IEntityTypeConfiguration<T>), keeping the Domain free of EF Core.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CareManagementDbContext).Assembly);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above: enums as text, UTC timestamps,
        // the xmin concurrency token (the ETag of a case and of a care plan) and the audit columns on cases, care_plans
        // and milestones.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="CareManagementDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class CareManagementDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<CareManagementDbContext>
{
    /// <inheritdoc />
    protected override CareManagementDbContext CreateDbContext(DbContextOptions<CareManagementDbContext> options) => new(options);
}
