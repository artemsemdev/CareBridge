using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.EntityFrameworkCore;

namespace Messaging.Sample.Producer;

/// <summary>An intake: one row per registration. The reference is unique, so a duplicate fails inside the transaction.</summary>
public sealed class Intake
{
    /// <summary>Gets the id.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the synthetic external reference.</summary>
    public required string ReferenceCode { get; init; }

    /// <summary>Gets when the intake was registered.</summary>
    public DateTimeOffset RegisteredAt { get; init; }
}

/// <summary>The producer's context: table <c>intakes</c> plus Wolverine's envelope tables (outbox).</summary>
/// <param name="options">The options.</param>
public sealed class ProducerDbContext(DbContextOptions<ProducerDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost.</summary>
    public const string ConnectionName = "sample-producer-db";

    /// <summary>Gets the intakes.</summary>
    public DbSet<Intake> Intakes => Set<Intake>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Intake>(intake =>
        {
            intake.Property(entity => entity.ReferenceCode).HasMaxLength(64);
            intake.HasIndex(entity => entity.ReferenceCode).IsUnique();
        });

        modelBuilder.MapCareBridgeMessageStorage();
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="ProducerDbContext"/> for <c>dotnet ef</c>.</summary>
public sealed class ProducerDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<ProducerDbContext>
{
    /// <inheritdoc />
    protected override ProducerDbContext CreateDbContext(DbContextOptions<ProducerDbContext> options) => new(options);
}
