using CareBridge.BuildingBlocks.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CareBridge.BuildingBlocks.Data.Migrations;

/// <summary>Configures the migration worker of <typeparamref name="TContext"/>.</summary>
/// <typeparam name="TContext">The context the worker migrates.</typeparam>
/// <param name="services">The host's services.</param>
public sealed class MigrationWorkerBuilder<TContext>(IServiceCollection services)
    where TContext : DbContext
{
    /// <summary>Gets the host's services.</summary>
    public IServiceCollection Services { get; } = services;

    /// <summary>
    /// Adds a migration step that runs after the EF Core migrations and before the seeders, as a scoped service.
    /// Steps run in the order they are added.
    /// </summary>
    /// <typeparam name="TStep">The step.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public MigrationWorkerBuilder<TContext> AddMigrationStep<TStep>()
        where TStep : class, IMigrationStep<TContext>
    {
        Services.AddScoped<IMigrationStep<TContext>, TStep>();
        return this;
    }

    /// <summary>
    /// Adds a seeder that runs after the migrations, as a scoped service. Seeders run in the order they are added.
    /// </summary>
    /// <typeparam name="TSeeder">The seeder.</typeparam>
    /// <returns>The same builder, for chaining.</returns>
    public MigrationWorkerBuilder<TContext> AddSeeder<TSeeder>()
        where TSeeder : class, ISeeder<TContext>
    {
        Services.AddScoped<ISeeder<TContext>, TSeeder>();
        return this;
    }
}
