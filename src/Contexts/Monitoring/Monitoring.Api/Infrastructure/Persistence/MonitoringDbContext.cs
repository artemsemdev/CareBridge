using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.EntityFrameworkCore;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Infrastructure.Persistence;

/// <summary>
/// The Monitoring database (PostgreSQL 18, one database per context): the <see cref="Observation"/> and <see cref="Alert"/>
/// aggregates plus Wolverine's outbox and inbox tables, so business rows and integration events are saved in one
/// transaction (docs/developer/data-access.md and docs/developer/messaging.md). The rules are embedded JSON, not rows; the
/// projection of active cases joins it with #71.
/// </summary>
/// <remarks>
/// Public so that Monitoring.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/Monitoring/Monitoring.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </remarks>
/// <param name="options">The options.</param>
public sealed class MonitoringDbContext(DbContextOptions<MonitoringDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("monitoring", ...)</c>).</summary>
    public const string ConnectionName = "monitoring-db";

    /// <summary>Gets the observations.</summary>
    public DbSet<Observation> Observations => Set<Observation>();

    /// <summary>Gets the alerts.</summary>
    public DbSet<Alert> Alerts => Set<Alert>();

    /// <summary>
    /// Gets the version of a tracked aggregate: its row's <c>xmin</c>, which PostgreSQL changes on every update and EF Core
    /// reads back after every save. An alert's ETag is made from it.
    /// </summary>
    /// <typeparam name="TAggregate">The aggregate type.</typeparam>
    /// <param name="aggregate">The tracked aggregate root.</param>
    /// <returns>The version.</returns>
    public uint VersionOf<TAggregate>(TAggregate aggregate)
        where TAggregate : class =>
        Entry(aggregate).Property<uint>(ConcurrencyToken.PropertyName).CurrentValue;

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The entity mappings in Infrastructure/Persistence (IEntityTypeConfiguration<T>), keeping the Domain free of EF Core.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MonitoringDbContext).Assembly);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above: enums as text, UTC timestamps,
        // the xmin concurrency token and the audit columns on observations and alerts.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="MonitoringDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class MonitoringDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<MonitoringDbContext>
{
    /// <inheritdoc />
    protected override MonitoringDbContext CreateDbContext(DbContextOptions<MonitoringDbContext> options) => new(options);
}
