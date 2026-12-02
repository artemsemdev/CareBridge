using CareBridge.BuildingBlocks.Data.Conventions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CareBridge.BuildingBlocks.Data.Auditing;

/// <summary>
/// Sets the audit columns that <see cref="CareBridgeModelBuilderExtensions.ApplyCareBridgeConventions"/> adds:
/// <c>created_at</c> and <c>created_by</c> when a row is inserted, <c>updated_at</c> and <c>updated_by</c> on
/// every insert and update. Times come from <see cref="TimeProvider"/>, so tests can use a fake clock.
/// </summary>
/// <param name="timeProvider">The clock.</param>
/// <param name="actorAccessor">The current actor, if the host registers one.</param>
public sealed class AuditingSaveChangesInterceptor(TimeProvider timeProvider, IAuditActorAccessor? actorAccessor = null)
    : SaveChangesInterceptor
{
    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);

        Stamp(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);

        Stamp(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var actor = actorAccessor?.CurrentActor;

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified) || !AuditColumns.IsAudited(entry.Metadata))
            {
                continue;
            }

            if (entry.State == EntityState.Added)
            {
                Set(entry, AuditColumns.CreatedAt, now);
                Set(entry, AuditColumns.CreatedBy, actor);
            }
            else
            {
                // Creation values are written once and never overwritten by an update.
                entry.Property(AuditColumns.CreatedAt).IsModified = false;
                entry.Property(AuditColumns.CreatedBy).IsModified = false;
            }

            Set(entry, AuditColumns.UpdatedAt, now);
            Set(entry, AuditColumns.UpdatedBy, actor);
        }
    }

    private static void Set(EntityEntry entry, string propertyName, object? value) =>
        entry.Property(propertyName).CurrentValue = value;
}
