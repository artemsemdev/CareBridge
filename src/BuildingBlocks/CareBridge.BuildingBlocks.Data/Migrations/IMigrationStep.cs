using Microsoft.EntityFrameworkCore;

namespace CareBridge.BuildingBlocks.Data.Migrations;

/// <summary>
/// A schema change that the migration worker applies after the context's EF Core migrations and before its seeders,
/// for database objects that EF Core does not own. The messaging building block (#39) uses it to create Wolverine's
/// outbox, inbox and dead-letter tables, which are excluded from the context's EF Core migrations.
/// Register implementations with <see cref="MigrationWorkerBuilder{TContext}.AddMigrationStep{TStep}"/>; they run in
/// registration order.
/// </summary>
/// <remarks>
/// The worker runs on every start, so a step must be idempotent: applying it to an up-to-date database changes
/// nothing. Each step is traced as a <c>migrate-step &lt;Context&gt;</c> span.
/// </remarks>
/// <typeparam name="TContext">The context whose database is migrated.</typeparam>
public interface IMigrationStep<in TContext>
    where TContext : DbContext
{
    /// <summary>Applies the step.</summary>
    /// <param name="context">A context scoped to this worker run; its migrations are already applied.</param>
    /// <param name="cancellationToken">Cancelled when the worker is stopping.</param>
    /// <returns>A task that completes when the step is applied.</returns>
    Task MigrateAsync(TContext context, CancellationToken cancellationToken);
}
