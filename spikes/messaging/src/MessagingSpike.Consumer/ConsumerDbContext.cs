using Microsoft.EntityFrameworkCore;

namespace MessagingSpike.Consumer;

/// <summary>
/// One row per <b>handler execution that committed</b>. Deliberately has no unique key on IntakeId:
/// if the inbox failed to de-duplicate, a redelivered message would show up as a second row.
/// </summary>
public sealed class HandledEvent
{
    public long Id { get; init; }
    public Guid IntakeId { get; init; }
    public string? Reference { get; init; }
    public required string EventType { get; init; }
    public Guid MessageId { get; init; }
    public string? TraceId { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public DateTimeOffset HandledAt { get; init; }
}

public sealed class ConsumerDbContext(DbContextOptions<ConsumerDbContext> options) : DbContext(options)
{
    public DbSet<HandledEvent> HandledEvents => Set<HandledEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("consumer");
        modelBuilder.Entity<HandledEvent>(e =>
        {
            e.ToTable("handled_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.EventType).HasMaxLength(128);
            e.Property(x => x.Reference).HasMaxLength(64);
            e.HasIndex(x => x.IntakeId);
        });
    }
}
