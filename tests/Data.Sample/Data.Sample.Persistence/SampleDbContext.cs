using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using Microsoft.EntityFrameworkCore;

namespace Data.Sample.Persistence;

/// <summary>The sample context: one table, <c>sample_items</c>, with every CareBridge data convention applied.</summary>
/// <param name="options">The options.</param>
public sealed class SampleDbContext(DbContextOptions<SampleDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("data-sample", ...)</c>).</summary>
    public const string ConnectionName = "data-sample-db";

    /// <summary>Gets the sample items.</summary>
    public DbSet<SampleItem> SampleItems => Set<SampleItem>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SampleItem>(item =>
        {
            item.Property(entity => entity.Name).HasMaxLength(200);
            item.HasIndex(entity => entity.Status);
        });

        // Last, so that the conventions see every entity and property configured above.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="SampleDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class SampleDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<SampleDbContext>
{
    /// <inheritdoc />
    protected override SampleDbContext CreateDbContext(DbContextOptions<SampleDbContext> options) => new(options);
}
