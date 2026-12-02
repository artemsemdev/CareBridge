using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.EntityFrameworkCore;

namespace Messaging.Sample.Consumer;

/// <summary>
/// One row per handler execution that committed. Deliberately without a unique key on the intake: if the inbox failed to
/// discard a redelivery, it would show up as a second row.
/// </summary>
public sealed class HandledEvent
{
    /// <summary>Gets the id.</summary>
    public long Id { get; init; }

    /// <summary>Gets the intake the event is about.</summary>
    public Guid IntakeId { get; init; }

    /// <summary>Gets the intake's reference, for <c>IntakeRegistered</c>.</summary>
    public string? ReferenceCode { get; init; }

    /// <summary>Gets the event's message type name.</summary>
    public required string MessageType { get; init; }

    /// <summary>Gets the Service Bus message id (the Wolverine envelope id).</summary>
    public Guid MessageId { get; init; }

    /// <summary>Gets the W3C trace id that was current in the handler.</summary>
    public string? TraceId { get; init; }

    /// <summary>Gets when the follow-up was due, for <c>IntakeFollowUpDue</c>.</summary>
    public DateTimeOffset? DueAt { get; init; }

    /// <summary>Gets when the handler ran.</summary>
    public DateTimeOffset HandledAt { get; init; }
}

/// <summary>The consumer's context: table <c>handled_events</c> plus Wolverine's envelope tables (inbox).</summary>
/// <param name="options">The options.</param>
public sealed class ConsumerDbContext(DbContextOptions<ConsumerDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost.</summary>
    public const string ConnectionName = "sample-consumer-db";

    /// <summary>Gets the handled events.</summary>
    public DbSet<HandledEvent> HandledEvents => Set<HandledEvent>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HandledEvent>(handled =>
        {
            handled.Property(entity => entity.MessageType).HasMaxLength(200);
            handled.Property(entity => entity.ReferenceCode).HasMaxLength(64);
            handled.Property(entity => entity.TraceId).HasMaxLength(32);
            handled.HasIndex(entity => entity.IntakeId);
        });

        modelBuilder.MapCareBridgeMessageStorage();
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="ConsumerDbContext"/> for <c>dotnet ef</c>.</summary>
public sealed class ConsumerDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<ConsumerDbContext>
{
    /// <inheritdoc />
    protected override ConsumerDbContext CreateDbContext(DbContextOptions<ConsumerDbContext> options) => new(options);
}
