using CareBridge.Bff.Demo;
using CareBridge.Bff.Sessions;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CareBridge.Bff.Persistence;

/// <summary>
/// The BFF's own database (ADR-018 §1): the server-side sessions behind the cookie, the ASP.NET Core Data Protection key
/// ring that protects the cookie and the stored tickets, and the synthetic data generator's runs for the demo banner
/// (#99).
/// </summary>
/// <param name="options">The options.</param>
public sealed class BffDbContext(DbContextOptions<BffDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>The connection name: the database resource name in the AppHost.</summary>
    public const string ConnectionName = "bff-db";

    /// <summary>Gets the server-side sessions.</summary>
    public DbSet<UserSession> UserSessions => Set<UserSession>();

    /// <summary>Gets the Data Protection keys.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Gets the synthetic data generator's runs (#99): the generator writes them, the BFF reads the latest.</summary>
    public DbSet<DemoRun> DemoRuns => Set<DemoRun>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<UserSession>(session =>
        {
            session.HasKey(entity => entity.KeyHash);
            session.Property(entity => entity.KeyHash).HasMaxLength(UserSession.KeyHashLength).IsFixedLength();
            session.Property(entity => entity.Subject).HasMaxLength(255);
            session.Property(entity => entity.SessionId).HasMaxLength(255);
            session.HasIndex(entity => entity.Subject);
            session.HasIndex(entity => entity.SessionId);
            session.HasIndex(entity => entity.ExpiresAt);

            // Infrastructure state, not a domain record: no audit columns and no xmin token. A session row is written
            // by the cookie handler only, and the last renewal wins.
            session.ExcludeFromCareBridgeConventions();
        });

        // The table's shape is owned by ASP.NET Core Data Protection.
        modelBuilder.Entity<DataProtectionKey>().ExcludeFromCareBridgeConventions();

        // Written by tools/SyntheticData with plain SQL (INSERT INTO demo_runs (id, seed, completed_at)); read here.
        modelBuilder.Entity<DemoRun>(run =>
        {
            run.HasKey(entity => entity.Id);
            run.Property(entity => entity.Id).ValueGeneratedNever();
            run.HasIndex(entity => entity.CompletedAt);
            run.ExcludeFromCareBridgeConventions();
        });

        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="BffDbContext"/> for <c>dotnet ef</c>.</summary>
public sealed class BffDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<BffDbContext>
{
    /// <inheritdoc />
    protected override BffDbContext CreateDbContext(DbContextOptions<BffDbContext> options) => new(options);
}
