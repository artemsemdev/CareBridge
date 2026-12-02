using CareBridge.BuildingBlocks.Data;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace CareBridge.BuildingBlocks.Messaging.Storage;

/// <summary>Maps Wolverine's envelope tables into a context's EF Core model.</summary>
public static class MessageStorageModelBuilderExtensions
{
    /// <summary>
    /// Maps Wolverine's incoming and outgoing envelope tables into the model, so the outbox rows are written by the same
    /// <c>SaveChanges</c>, in the same transaction, as the business rows (ADR-016 §1). Call it in
    /// <c>OnModelCreating</c> of every context that uses messaging, before
    /// <see cref="CareBridgeModelBuilderExtensions.ApplyCareBridgeConventions"/>:
    /// <code>
    /// protected override void OnModelCreating(ModelBuilder modelBuilder)
    /// {
    ///     modelBuilder.ApplyConfigurationsFromAssembly(typeof(MonitoringDbContext).Assembly);
    ///     modelBuilder.MapCareBridgeMessageStorage();
    ///     modelBuilder.ApplyCareBridgeConventions();
    /// }
    /// </code>
    /// </summary>
    /// <remarks>
    /// <para>
    /// The envelope entities are <b>excluded from the CareBridge conventions</b> (no <c>xmin</c> token, audit columns or
    /// converters; Wolverine owns their shape) and <b>excluded from the context's EF Core migrations</b>. Wolverine
    /// creates and upgrades its tables itself, in the migration worker
    /// (<see cref="MessageStoreMigrationWorkerBuilderExtensions.AddMessageStore{TContext}"/>), because Wolverine 6's own
    /// EF Core migration support fails on EF Core 11 (ADR-016, spike finding F-3). The API never creates them at run
    /// time.
    /// </para>
    /// <para>
    /// Mapping the tables in <c>OnModelCreating</c> rather than through Wolverine's model customizer keeps the run-time
    /// model, the design-time model and the migrations snapshot identical.
    /// </para>
    /// </remarks>
    /// <param name="modelBuilder">The model builder passed to <c>OnModelCreating</c>.</param>
    /// <param name="schema">The schema of the envelope tables; must match <see cref="CareBridgeMessagingOptions.Schema"/>.</param>
    /// <returns>The same model builder, for chaining.</returns>
    public static ModelBuilder MapCareBridgeMessageStorage(this ModelBuilder modelBuilder, string schema = CareBridgeMessagingOptions.DefaultSchema)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        var before = modelBuilder.Model.GetEntityTypes().ToHashSet();
        modelBuilder.MapWolverineEnvelopeStorage(schema);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(type => !before.Contains(type)).ToList())
        {
            var entity = modelBuilder.Entity(entityType.ClrType);
            entity.ExcludeFromCareBridgeConventions();
            entity.Metadata.SetIsTableExcludedFromMigrations(true);
        }

        return modelBuilder;
    }

    /// <summary>Checks whether an entity type is one of Wolverine's envelope tables.</summary>
    /// <param name="entityType">The entity type.</param>
    /// <returns><see langword="true"/> for a Wolverine envelope entity.</returns>
    public static bool IsMessageStorage(this Microsoft.EntityFrameworkCore.Metadata.IReadOnlyEntityType entityType)
    {
        ArgumentNullException.ThrowIfNull(entityType);

        return entityType.ClrType.Namespace?.StartsWith("Wolverine", StringComparison.Ordinal) == true;
    }
}
