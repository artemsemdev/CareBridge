using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CareBridge.BuildingBlocks.Data.Design;

/// <summary>
/// Base class for the design-time factory that <c>dotnet ef</c> uses to create a context when it adds a migration,
/// checks for model changes or builds a migration bundle. Derive one sealed class per context, in the context's
/// assembly:
/// <code>
/// public sealed class CareManagementDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory&lt;CareManagementDbContext&gt;
/// {
///     protected override CareManagementDbContext CreateDbContext(DbContextOptions&lt;CareManagementDbContext&gt; options) => new(options);
/// }
/// </code>
/// </summary>
/// <remarks>
/// The factory configures the same provider options as the running service
/// (<see cref="CareBridgeNpgsqlOptionsExtensions.UseCareBridgeNpgsql"/>), so migrations get snake_case names, and it
/// needs no host, configuration or database: the placeholder connection string carries no credentials and is only
/// used if a command actually connects. Pass the real one with <c>--connection</c>, for example to a bundle.
/// </remarks>
/// <typeparam name="TContext">The context.</typeparam>
public abstract class CareBridgeDesignTimeDbContextFactory<TContext> : IDesignTimeDbContextFactory<TContext>
    where TContext : DbContext
{
    /// <summary>The placeholder connection string used at design time (no password).</summary>
    public const string DesignTimeConnectionString = "Host=localhost;Database=carebridge_design_time";

    /// <inheritdoc />
    public TContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TContext>();
        options.UseCareBridgeNpgsql(DesignTimeConnectionString);
        return CreateDbContext(options.Options);
    }

    /// <summary>Creates the context with the design-time options.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The context.</returns>
    protected abstract TContext CreateDbContext(DbContextOptions<TContext> options);
}
