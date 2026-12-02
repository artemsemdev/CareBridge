using Microsoft.EntityFrameworkCore;

namespace CareBridge.BuildingBlocks.Data.Seeding;

/// <summary>
/// The default seeder: writes nothing. The migration worker registers it for every context, so the seed step
/// always runs, and a context without seed data needs no code.
/// </summary>
/// <typeparam name="TContext">The context whose database is (not) seeded.</typeparam>
public sealed class NoOpSeeder<TContext> : ISeeder<TContext>
    where TContext : DbContext
{
    /// <inheritdoc />
    public Task SeedAsync(TContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
