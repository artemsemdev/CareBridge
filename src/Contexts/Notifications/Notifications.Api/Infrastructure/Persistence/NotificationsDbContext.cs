using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Conventions;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.EntityFrameworkCore;
using Notifications.Domain.Delivery;

namespace Notifications.Api.Infrastructure.Persistence;

/// <summary>
/// The Notifications database (PostgreSQL 18, one database per context): the <see cref="Notification"/> aggregate (every
/// in-app notification and every e-mail) plus Wolverine's outbox and inbox tables, so notifications, their events and the
/// handled alert events are saved in one transaction (docs/developer/data-access.md and docs/developer/messaging.md).
/// </summary>
/// <remarks>
/// Public so that Notifications.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/Notifications/Notifications.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </remarks>
/// <param name="options">The options.</param>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("notifications", ...)</c>).</summary>
    public const string ConnectionName = "notifications-db";

    /// <summary>Gets the notifications.</summary>
    public DbSet<Notification> Notifications => Set<Notification>();

    /// <summary>Gets the version of a tracked aggregate: its row's <c>xmin</c>, which PostgreSQL changes on every update.</summary>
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
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above: enums as text, UTC timestamps,
        // the xmin concurrency token and the audit columns.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="NotificationsDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class NotificationsDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<NotificationsDbContext>
{
    /// <inheritdoc />
    protected override NotificationsDbContext CreateDbContext(DbContextOptions<NotificationsDbContext> options) => new(options);
}
