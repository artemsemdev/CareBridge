using Microsoft.EntityFrameworkCore;

namespace CareBridge.BuildingBlocks.Data.Seeding;

/// <summary>
/// Writes data into a context's database after the migration worker has applied the migrations, for example the
/// synthetic data from the generator (ADR-010: synthetic data only). Register implementations with
/// <see cref="Migrations.MigrationWorkerBuilder{TContext}.AddSeeder{TSeeder}"/>; they run in registration order.
/// </summary>
/// <remarks>
/// The worker runs on every start, so a seeder must be idempotent: check whether its data is already there before
/// inserting it. The worker runs each seeder inside the context's execution strategy and clears the change tracker
/// before a retry, so a seeder that needs a transaction can open one with
/// <c>context.Database.BeginTransactionAsync</c>.
/// </remarks>
/// <typeparam name="TContext">The context whose database is seeded.</typeparam>
public interface ISeeder<in TContext>
    where TContext : DbContext
{
    /// <summary>Seeds the database.</summary>
    /// <param name="context">A context scoped to this seeder run.</param>
    /// <param name="cancellationToken">Cancelled when the worker is stopping.</param>
    /// <returns>A task that completes when the data is saved.</returns>
    Task SeedAsync(TContext context, CancellationToken cancellationToken);
}
