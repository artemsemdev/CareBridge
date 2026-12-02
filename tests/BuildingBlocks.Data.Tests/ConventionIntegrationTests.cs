using BuildingBlocks.Data.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Data.Conventions;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace BuildingBlocks.Data.Tests;

/// <summary>
/// Checks the conventions against a real PostgreSQL 18 database migrated with the sample's migrations, using a
/// context registered through <c>AddCareBridgeDbContext</c> as a service would register it.
/// </summary>
[Collection(PostgreSqlCollectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class ConventionIntegrationTests(PostgreSqlFixture postgres)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 9, 30, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TableAndColumns_InTheDatabase_AreSnakeCase()
    {
        using var host = await MigratedHostAsync();
        var (scope, context) = host.CreateContext();
        await using var _ = scope;

        var columns = await context.Database
            .SqlQuery<string>($"SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name = 'sample_items'")
            .ToListAsync(CancellationToken);

        // xmin is a PostgreSQL system column: every table has it, and the migration does not create it.
        columns.ShouldBe(
            ["id", "name", "status", "priority", "due_at", "completed_at", "created_at", "created_by", "updated_at", "updated_by"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Enums_AreStoredAsTheirNames()
    {
        using var host = await MigratedHostAsync();
        var id = await InsertAsync(host, item => item.Priority = SampleItemPriority.High);

        var (scope, context) = host.CreateContext();
        await using var _ = scope;
        var stored = await context.Database
            .SqlQuery<string>($"SELECT status || '/' || priority AS \"Value\" FROM sample_items WHERE id = {id}")
            .SingleAsync(CancellationToken);

        stored.ShouldBe("InProgress/High");
        (await context.SampleItems.SingleAsync(item => item.Status == SampleItemStatus.InProgress, CancellationToken)).Id.ShouldBe(id);
    }

    [Fact]
    public async Task DateTimeOffsets_AreStoredAndReadInUtc_AndQueryParametersAreNormalized()
    {
        using var host = await MigratedHostAsync();
        var dueAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(2));

        // Npgsql alone refuses to write an offset other than zero to timestamptz; the converter makes it UTC first.
        var id = await InsertAsync(host, item => item.DueAt = dueAt);

        var (scope, context) = host.CreateContext();
        await using var _ = scope;
        var storedUtc = await context.Database
            .SqlQuery<string>($"SELECT to_char(due_at AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI') AS \"Value\" FROM sample_items WHERE id = {id}")
            .SingleAsync(CancellationToken);
        storedUtc.ShouldBe("2026-12-02 08:00");

        var read = await context.SampleItems.SingleAsync(item => item.DueAt == dueAt, CancellationToken);
        read.Id.ShouldBe(id);
        read.DueAt.Offset.ShouldBe(TimeSpan.Zero);
        read.DueAt.ShouldBe(dueAt);
    }

    [Fact]
    public async Task ConflictingUpdate_ThrowsDbUpdateConcurrencyException()
    {
        using var host = await MigratedHostAsync();
        var id = await InsertAsync(host);

        var (firstScope, first) = host.CreateContext();
        var (secondScope, second) = host.CreateContext();
        await using var _ = firstScope;
        await using var __ = secondScope;

        var firstCopy = await first.SampleItems.SingleAsync(item => item.Id == id, CancellationToken);
        var secondCopy = await second.SampleItems.SingleAsync(item => item.Id == id, CancellationToken);
        var versionBefore = first.Entry(firstCopy).Property<uint>(ConcurrencyToken.PropertyName).CurrentValue;
        versionBefore.ShouldNotBe(0u);

        firstCopy.Status = SampleItemStatus.Completed;
        await first.SaveChangesAsync(CancellationToken);
        first.Entry(firstCopy).Property<uint>(ConcurrencyToken.PropertyName).CurrentValue.ShouldNotBe(versionBefore);

        secondCopy.Name = "Edited from a stale copy";
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(CancellationToken));
    }

    [Fact]
    public async Task AuditColumns_AreSetFromTheTimeProviderAndActor_AndCreationValuesNeverChange()
    {
        var clock = new FakeTimeProvider(Start);
        var actor = new TestActor { CurrentActor = "nurse-001" };
        using var host = SampleHost.Build(await postgres.CreateDatabaseAsync(), clock, actor);
        await host.MigrateAsync();

        var id = await InsertAsync(host);
        (await AuditAsync(host, id)).ShouldBe((Start, Start, "nurse-001", "nurse-001"));

        clock.Advance(TimeSpan.FromMinutes(45));
        actor.CurrentActor = "coordinator-002";
        var (scope, context) = host.CreateContext();
        await using (scope)
        {
            var item = await context.SampleItems.SingleAsync(row => row.Id == id, CancellationToken);
            item.Status = SampleItemStatus.Completed;

            // An attempt to rewrite the creation stamp is ignored.
            context.Entry(item).Property(AuditColumns.CreatedAt).CurrentValue = Start.AddYears(-1);
            context.Entry(item).Property(AuditColumns.CreatedBy).CurrentValue = "someone-else";
            await context.SaveChangesAsync(CancellationToken);
        }

        (await AuditAsync(host, id)).ShouldBe((Start, Start.AddMinutes(45), "nurse-001", "coordinator-002"));
    }

    [Fact]
    public async Task AuditActor_IsOptional()
    {
        using var host = SampleHost.Build(await postgres.CreateDatabaseAsync(), new FakeTimeProvider(Start));
        await host.MigrateAsync();

        var id = await InsertAsync(host);

        (await AuditAsync(host, id)).ShouldBe((Start, Start, null, null));
    }

    private async Task<IHost> MigratedHostAsync()
    {
        var host = SampleHost.Build(await postgres.CreateDatabaseAsync());
        await host.MigrateAsync();
        return host;
    }

    private static async Task<Guid> InsertAsync(IHost host, Action<SampleItem>? configure = null)
    {
        var item = new SampleItem
        {
            Id = Guid.CreateVersion7(),
            Name = "Call patient",
            Status = SampleItemStatus.InProgress,
            DueAt = Start.AddDays(1),
        };
        configure?.Invoke(item);

        var (scope, context) = host.CreateContext();
        await using (scope)
        {
            context.SampleItems.Add(item);
            await context.SaveChangesAsync(CancellationToken);
        }

        return item.Id;
    }

    private static async Task<(DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? CreatedBy, string? UpdatedBy)> AuditAsync(IHost host, Guid id)
    {
        var (scope, context) = host.CreateContext();
        await using (scope)
        {
            var row = await context.SampleItems
                .Where(item => item.Id == id)
                .Select(item => new
                {
                    CreatedAt = EF.Property<DateTimeOffset>(item, AuditColumns.CreatedAt),
                    UpdatedAt = EF.Property<DateTimeOffset>(item, AuditColumns.UpdatedAt),
                    CreatedBy = EF.Property<string?>(item, AuditColumns.CreatedBy),
                    UpdatedBy = EF.Property<string?>(item, AuditColumns.UpdatedBy),
                })
                .SingleAsync(CancellationToken);

            return (row.CreatedAt, row.UpdatedAt, row.CreatedBy, row.UpdatedBy);
        }
    }
}
