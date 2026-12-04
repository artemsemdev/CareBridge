using Audit.Domain.Records;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Design;
using CareBridge.BuildingBlocks.Messaging.Storage;
using Microsoft.EntityFrameworkCore;

namespace Audit.Api.Infrastructure.Persistence;

/// <summary>
/// The Audit database (PostgreSQL 18, one database per context): the append-only <c>audit_records</c> table plus
/// Wolverine's inbox and outbox tables in their own schema (docs/developer/messaging.md, docs/architecture/audit-log.md).
/// </summary>
/// <remarks>
/// <para>
/// The migrator connects as the database owner; the API as a login that is a member of
/// <see cref="AppendOnlyAccess.WriterRole"/>, which may only read and insert audit records (no UPDATE, DELETE or
/// TRUNCATE) and has the ordinary rights on Wolverine's tables. The grants are part of the migrations.
/// </para>
/// <para>
/// Public so that Audit.Migrator can apply its migrations. Add a migration from the repository root with
/// <c>dotnet ef migrations add &lt;Name&gt; --project src/Contexts/Audit/Audit.Api --output-dir Infrastructure/Persistence/Migrations</c>.
/// </para>
/// </remarks>
/// <param name="options">The options.</param>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    /// <summary>The connection name: the database resource name in the AppHost (<c>AddCareBridgeContext("audit", ...)</c>).</summary>
    public const string ConnectionName = "audit-db";

    /// <summary>Gets the audit records.</summary>
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The entity mappings in Infrastructure/Persistence (IEntityTypeConfiguration<T>), keeping the Domain free of EF Core.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AuditDbContext).Assembly);

        // Wolverine's envelope tables: created by the migrator's message store step, never by EF Core migrations.
        modelBuilder.MapCareBridgeMessageStorage();

        // Last, so that the conventions see every entity and property configured above. The audit record opts out of
        // the concurrency token and the created/updated columns: it is never updated, and its own fields say who and when.
        modelBuilder.ApplyCareBridgeConventions();
    }
}

/// <summary>Creates <see cref="AuditDbContext"/> for <c>dotnet ef</c> and migration bundles.</summary>
public sealed class AuditDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<AuditDbContext>
{
    /// <inheritdoc />
    protected override AuditDbContext CreateDbContext(DbContextOptions<AuditDbContext> options) => new(options);
}
