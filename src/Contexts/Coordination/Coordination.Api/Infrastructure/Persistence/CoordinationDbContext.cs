using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Coordination.Domain.Appointments;
using Coordination.Domain.CareTasks;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Infrastructure.Persistence;

/// <summary>
/// The Coordination database (PostgreSQL 18, one database per context): the <see cref="CareTask"/> and
/// <see cref="Appointment"/> aggregates plus Wolverine's outbox and inbox tables, so tasks, appointments, integration events
/// and scheduled missed-appointment checks are saved in one transaction (docs/developer/data-access.md and
/// docs/developer/messaging.md).
/// </summary>
/// <remarks>
/// Public so that Coordination.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/Coordination/Coordination.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </remarks>
/// <param name="options">The options.</param>
public sealed class CoordinationDbContext(DbContextOptions<CoordinationDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("coordination", ...)</c>).</summary>
    public const string ConnectionName = "coordination-db";

    /// <summary>Gets the tasks.</summary>
    public DbSet<CareTask> Tasks => Set<CareTask>();

    /// <summary>Gets the appointments.</summary>
    public DbSet<Appointment> Appointments => Set<Appointment>();

    /// <summary>
    /// Gets the version of a tracked aggregate: its row's <c>xmin</c>, which PostgreSQL changes on every update and EF Core
    /// reads back after every save. A task's or an appointment's ETag is made from it.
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
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CoordinationDbContext).Assembly);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above: enums as text, UTC timestamps,
        // the xmin concurrency token and the audit columns on tasks and appointments.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="CoordinationDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class CoordinationDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<CoordinationDbContext>
{
    /// <inheritdoc />
    protected override CoordinationDbContext CreateDbContext(DbContextOptions<CoordinationDbContext> options) => new(options);
}
