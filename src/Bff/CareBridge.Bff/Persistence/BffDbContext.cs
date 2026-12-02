using CareBridge.Bff.Sessions;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CareBridge.Bff.Persistence;

/// <summary>
/// The BFF's own database (ADR-018 §1): the server-side sessions behind the cookie, and the ASP.NET Core Data
/// Protection key ring that protects the cookie and the stored tickets.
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

        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="BffDbContext"/> for <c>dotnet ef</c>.</summary>
public sealed class BffDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<BffDbContext>
{
    /// <inheritdoc />
    protected override BffDbContext CreateDbContext(DbContextOptions<BffDbContext> options) => new(options);
}
