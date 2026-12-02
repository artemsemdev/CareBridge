using System.Diagnostics;
using BuildingBlocks.Data.Tests.Infrastructure;
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;
using CareBridge.BuildingBlocks.Data.Seeding;
using Data.Sample.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BuildingBlocks.Data.Tests;

/// <summary>
/// Runs the migration worker host the way a migrator's <c>Program.cs</c> does and checks its exit code, the
/// migrated schema, the seeders and the trace it emits.
/// </summary>
[Collection(PostgreSqlCollectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class MigrationWorkerTests(PostgreSqlFixture postgres)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Worker_MigratesSeedsAndExitsWithZero_AndASecondRunChangesNothing()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        (await RunWorkerAsync(connectionString, worker => worker.AddSeeder<SampleSeeder>())).ShouldBe(0);
        (await RunWorkerAsync(connectionString, worker => worker.AddSeeder<SampleSeeder>())).ShouldBe(0);

        using var host = SampleHost.Build(connectionString);
        var (scope, context) = host.CreateContext();
        await using var _ = scope;
        (await context.Database.GetPendingMigrationsAsync(CancellationToken)).ShouldBeEmpty();
        (await context.SampleItems.OrderBy(item => item.Name).Select(item => item.Name).ToListAsync(CancellationToken))
            .ShouldBe(SampleSeeder.Items.Select(item => item.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Worker_WithoutSeeders_RunsTheNoOpSeeder()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        (await RunWorkerAsync(connectionString)).ShouldBe(0);

        using var host = SampleHost.Build(connectionString);
        var (scope, context) = host.CreateContext();
        await using var _ = scope;
        (await context.SampleItems.CountAsync(CancellationToken)).ShouldBe(0);
    }

    [Fact]
    public async Task Worker_WhenTheDatabaseIsUnreachable_ExitsWithOne()
    {
        // Nothing listens on port 1; retries are disabled so the failure is immediate.
        var unreachable = new NpgsqlConnectionStringBuilder(await postgres.CreateDatabaseAsync()) { Host = "127.0.0.1", Port = 1, Timeout = 2 }.ConnectionString;

        (await RunWorkerAsync(unreachable, disableRetry: true)).ShouldBe(1);
    }

    [Fact]
    public async Task Worker_WhenASeederFails_ExitsWithOne()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        (await RunWorkerAsync(connectionString, worker => worker.AddSeeder<FailingSeeder>())).ShouldBe(1);
    }

    [Fact]
    public async Task Worker_EmitsMigrateAndSeedSpans()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MigrationTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (spans)
                {
                    spans.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        (await RunWorkerAsync(connectionString, worker => worker.AddSeeder<SampleSeeder>())).ShouldBe(0);

        lock (spans)
        {
            var migrate = spans.Where(span => span.DisplayName == "migrate SampleDbContext").ShouldHaveSingleItem();
            migrate.GetTagItem("carebridge.db_context").ShouldBe(nameof(SampleDbContext));
            migrate.Status.ShouldBe(ActivityStatusCode.Ok);
            migrate.GetTagItem("carebridge.migrations.pending").ShouldBe(1);

            spans.Where(span => span.DisplayName == "seed SampleDbContext" && span.ParentSpanId == migrate.SpanId)
                .Select(span => span.GetTagItem("carebridge.seeder"))
                .ShouldBe(["NoOpSeeder", nameof(SampleSeeder)]);
        }
    }

    [Fact]
    public async Task Worker_RunsMigrationStepsAfterTheMigrationsAndBeforeTheSeeders()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        RecordingStep.Calls.Clear();

        (await RunWorkerAsync(connectionString, worker => worker
            .AddSeeder<RecordingSeeder>()
            .AddMigrationStep<RecordingStep>())).ShouldBe(0);

        RecordingStep.Calls.ShouldBe(["step: 0 pending", "seed"]);
    }

    [Fact]
    public async Task Worker_WhenAMigrationStepFails_ExitsWithOne()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        (await RunWorkerAsync(connectionString, worker => worker.AddMigrationStep<FailingStep>())).ShouldBe(1);
    }

    private static async Task<int> RunWorkerAsync(
        string connectionString,
        Action<MigrationWorkerBuilder<SampleDbContext>>? configure = null,
        bool disableRetry = false)
    {
        var builder = SampleHost.CreateBuilder(connectionString);
        builder.AddCareBridgeDbContext<SampleDbContext>(SampleDbContext.ConnectionName, settings => settings.DisableRetry = disableRetry);
        var worker = builder.AddMigrationWorker<SampleDbContext>();
        configure?.Invoke(worker);

        using var host = builder.Build();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));

        return await host.RunMigrationWorkerAsync(timeout.Token);
    }

    private sealed class RecordingStep : IMigrationStep<SampleDbContext>
    {
        public static List<string> Calls { get; } = [];

        public async Task MigrateAsync(SampleDbContext context, CancellationToken cancellationToken)
        {
            var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken);
            Calls.Add($"step: {pending.Count()} pending");
        }
    }

    private sealed class RecordingSeeder : ISeeder<SampleDbContext>
    {
        public Task SeedAsync(SampleDbContext context, CancellationToken cancellationToken)
        {
            RecordingStep.Calls.Add("seed");
            return Task.CompletedTask;
        }
    }

    private sealed class FailingStep : IMigrationStep<SampleDbContext>
    {
        public Task MigrateAsync(SampleDbContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The step failed on purpose.");
    }

    private sealed class FailingSeeder : ISeeder<SampleDbContext>
    {
        public Task SeedAsync(SampleDbContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Seeding failed on purpose.");
    }
}
