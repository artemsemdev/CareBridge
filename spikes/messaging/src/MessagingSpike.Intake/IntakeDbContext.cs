using Microsoft.EntityFrameworkCore;

namespace MessagingSpike.Intake;

public sealed class Intake
{
    public Guid Id { get; init; }

    /// <summary>Synthetic external reference; unique, so a duplicate POST fails inside the transaction.</summary>
    public required string Reference { get; init; }

    public DateTimeOffset RegisteredAt { get; init; }
}

public sealed class IntakeDbContext(DbContextOptions<IntakeDbContext> options) : DbContext(options)
{
    public DbSet<Intake> Intakes => Set<Intake>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("intake");
        modelBuilder.Entity<Intake>(e =>
        {
            e.ToTable("intakes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Reference).HasMaxLength(64);
            e.HasIndex(x => x.Reference).IsUnique();
        });
    }
}
