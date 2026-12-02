using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.EntityFrameworkCore;
using SampleContext.Domain.ExampleItems;

namespace SampleContext.Api.Infrastructure.Persistence;

/// <summary>
/// The SampleContext database (PostgreSQL 18, one database per context): the context's aggregates plus Wolverine's
/// outbox and inbox tables, so business rows and integration events are saved in one transaction
/// (docs/developer/data-access.md and docs/developer/messaging.md).
/// </summary>
/// <remarks>
/// Public so that SampleContext.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/SampleContext/SampleContext.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </remarks>
/// <param name="options">The options.</param>
public sealed class SampleContextDbContext(DbContextOptions<SampleContextDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("sample-context", ...)</c>).</summary>
    public const string ConnectionName = "sample-context-db";

    /// <summary>Gets the example items.</summary>
    public DbSet<ExampleItem> ExampleItems => Set<ExampleItem>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The entity mappings in Infrastructure/Persistence (IEntityTypeConfiguration<T>), keeping the Domain free of EF Core.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SampleContextDbContext).Assembly);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="SampleContextDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class SampleContextDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<SampleContextDbContext>
{
    /// <inheritdoc />
    protected override SampleContextDbContext CreateDbContext(DbContextOptions<SampleContextDbContext> options) => new(options);
}
