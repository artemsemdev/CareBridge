using BuildingBlocks.Data.Tests.Infrastructure;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BuildingBlocks.Data.Tests;

/// <summary>
/// The migration test of the test strategy (layer 5) for the sample context: every migration applies to an empty
/// PostgreSQL 18 database, applying them again changes nothing, and the model snapshot matches the model.
/// A real context copies these three tests into its own integration tests.
/// </summary>
[Collection(PostgreSqlCollectionDefinition.Name)]
public sealed class MigrationTests(PostgreSqlFixture postgres)
{
    [Fact]
    public void ModelSnapshot_HasNoPendingModelChanges()
    {
        using var context = new SampleDesignTimeDbContextFactory().CreateDbContext([]);

        // Fails when someone changes the model without running `dotnet ef migrations add`.
        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migrations_ApplyToAnEmptyDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = SampleHost.Build(await postgres.CreateDatabaseAsync());
        var (scope, context) = host.CreateContext();
        await using var _ = scope;

        (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ShouldBeEmpty();

        await context.Database.MigrateAsync(cancellationToken);

        (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ShouldBe(context.Database.GetMigrations());
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await TablesAsync(context, cancellationToken)).ShouldBe(["__EFMigrationsHistory", "sample_items"], ignoreOrder: true);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Migrations_ReappliedToAnUpToDateDatabase_AreANoOp()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = SampleHost.Build(await postgres.CreateDatabaseAsync());
        await host.MigrateAsync();

        var (scope, context) = host.CreateContext();
        await using var _ = scope;
        context.SampleItems.Add(new SampleItem { Name = "Survives a re-run", DueAt = DateTimeOffset.UtcNow });
        await context.SaveChangesAsync(cancellationToken);
        var schemaBefore = await SchemaAsync(context, cancellationToken);

        // No migration is pending, so EF Core generates no migration SQL at all...
        var migrator = context.GetService<IMigrator>();
        migrator.GenerateScript(
            fromMigration: context.Database.GetMigrations().Last(),
            options: MigrationsSqlGenerationOptions.Idempotent).ShouldBeEmpty();

        // ...and applying the migrations again succeeds without touching the schema or the data.
        await context.Database.MigrateAsync(cancellationToken);

        (await SchemaAsync(context, cancellationToken)).ShouldBe(schemaBefore);
        (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).Count().ShouldBe(context.Database.GetMigrations().Count());
        (await context.SampleItems.CountAsync(cancellationToken)).ShouldBe(1);
    }

    private static async Task<List<string>> TablesAsync(SampleDbContext context, CancellationToken cancellationToken) =>
        await context.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
            .ToListAsync(cancellationToken);

    private static async Task<List<string>> SchemaAsync(SampleDbContext context, CancellationToken cancellationToken) =>
        await context.Database
            .SqlQuery<string>(
                $"""
                SELECT table_name || '.' || column_name || ':' || data_type || ':' || is_nullable AS "Value"
                FROM information_schema.columns WHERE table_schema = 'public'
                ORDER BY table_name, ordinal_position
                """)
            .ToListAsync(cancellationToken);
}
