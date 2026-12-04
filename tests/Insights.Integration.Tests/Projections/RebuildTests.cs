using CareBridge.BuildingBlocks.Testing.Categories;
using Insights.Api.Infrastructure.Projections;
using Insights.Domain.Projections;
using Insights.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Co = Coordination.Contracts;
using Mo = Monitoring.Contracts;

namespace Insights.Integration.Tests.Projections;

/// <summary>
/// The rebuild from the event archive on PostgreSQL 18: the projections the live consumer built and the ones a rebuild
/// builds have the same checksum, whatever order the events arrived in; a rebuild restores lost projections; and events
/// projected while a rebuild runs are not lost.
/// </summary>
[Collection(InsightsIntegrationTestGroup.Name)]
public sealed class RebuildTests(InsightsIntegrationFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Rebuild_OfLiveProjections_GivesAnIdenticalChecksum_AndLogsIt()
    {
        var database = await MigratedAsync("rebuild_equal");
        var events = ContractScenario.Generate(seed: 86, cases: 8, DateTimeOffset.UtcNow);

        // Live, in the worst order: newest first, with every tenth event delivered twice.
        await InsightsIntegrationFixture.ProjectAsync(database, events.Reverse().Concat(events.Where((_, index) => index % 10 == 0)));
        var live = await InsightsIntegrationFixture.ChecksumAsync(database);

        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken, rebuild: true)).ShouldBe(0);

        (await InsightsIntegrationFixture.ChecksumAsync(database)).ShouldBe(live);
        await using var db = InsightsIntegrationFixture.Open(database.ConnectionString);
        var run = (await ProjectionRebuilder.LatestAsync(db, CancellationToken)).ShouldNotBeNull();
        run.ChecksumBefore.ShouldBe(live);
        run.ChecksumAfter.ShouldBe(live);
        run.ReplayedEvents.ShouldBe(events.Count);
        run.TailEvents.ShouldBe(0);
    }

    [IntegrationFact]
    public async Task Rebuild_InAnotherDatabase_FromTheSameEventsInAnotherOrder_GivesTheSameChecksum()
    {
        var inOrder = await MigratedAsync("rebuild_order_a");
        var shuffled = await MigratedAsync("rebuild_order_b");
        var events = ContractScenario.Generate(seed: 17, cases: 6, DateTimeOffset.UtcNow);
        var random = new Random(4);

        await InsightsIntegrationFixture.ProjectAsync(inOrder, events);
        await InsightsIntegrationFixture.ProjectAsync(shuffled, events.OrderBy(_ => random.Next()));

        (await InsightsIntegrationFixture.ChecksumAsync(shuffled)).ShouldBe(await InsightsIntegrationFixture.ChecksumAsync(inOrder));
    }

    [IntegrationFact]
    public async Task Rebuild_RestoresProjectionsThatWereLost()
    {
        var database = await MigratedAsync("rebuild_restore");
        await InsightsIntegrationFixture.ProjectAsync(database, ContractScenario.Generate(seed: 5, cases: 4, DateTimeOffset.UtcNow));
        var live = await InsightsIntegrationFixture.ChecksumAsync(database);
        await InsightsIntegrationFixture.ScalarAsync(
            database,
            "truncate case_timeline, case_state, alert_state, task_state, milestone_state, appointment_state, alert_stats_daily; select 0");
        (await InsightsIntegrationFixture.ChecksumAsync(database)).ShouldNotBe(live);

        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken, rebuild: true)).ShouldBe(0);

        (await InsightsIntegrationFixture.ChecksumAsync(database)).ShouldBe(live);
    }

    [IntegrationFact]
    public async Task EventsProjectedDuringARebuild_AreInTheRebuiltProjections()
    {
        var database = await MigratedAsync("rebuild_live");
        var now = DateTimeOffset.UtcNow;
        var before = ContractScenario.Generate(seed: 1, cases: 3, now);
        var during = ContractScenario.Generate(seed: 2, cases: 2, now);
        var atTheSwap = ContractScenario.Generate(seed: 3, cases: 1, now);
        await InsightsIntegrationFixture.ProjectAsync(database, before);

        await using var db = InsightsIntegrationFixture.Open(database.ConnectionString);
        var rebuilder = new ProjectionRebuilder(TimeProvider.System, NullLogger<ProjectionRebuilder>.Instance);
        Task? racing = null;
        rebuilder.BeforeSwap = async _ =>
        {
            // Archived and projected into the old tables after the replay's snapshot: the swap's tail.
            await InsightsIntegrationFixture.ProjectAsync(database, during);

            // Projected while the swap starts: each event either commits before the swap takes the gate (the tail) or
            // waits for it and lands in the new tables.
            racing = Task.Run(() => InsightsIntegrationFixture.ProjectAsync(database, atTheSwap), CancellationToken);
        };

        var run = await rebuilder.RebuildAsync(db, CancellationToken);
        await racing!;

        run.TailEvents.ShouldBeGreaterThanOrEqualTo(during.Count);
        var expected = await MigratedAsync("rebuild_live_expected");
        await InsightsIntegrationFixture.ProjectAsync(expected, [.. before, .. during, .. atTheSwap]);
        (await InsightsIntegrationFixture.ChecksumAsync(database)).ShouldBe(await InsightsIntegrationFixture.ChecksumAsync(expected));
        (await InsightsIntegrationFixture.ScalarAsync(database, "select count(*) from event_archive")).ShouldBe(before.Count + during.Count + atTheSwap.Count);
    }

    [IntegrationFact]
    public async Task Rebuild_WhenTheProjectionVersionChanged_RunsWithoutBeingAsked()
    {
        var database = await MigratedAsync("rebuild_version");
        await InsightsIntegrationFixture.ScalarAsync(database, "update projection_rebuilds set projection_version = 0; select 0");

        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);

        await using var db = InsightsIntegrationFixture.Open(database.ConnectionString);
        (await db.ProjectionRebuilds.CountAsync(CancellationToken)).ShouldBe(2);
        (await ProjectionRebuilder.LatestAsync(db, CancellationToken)).ShouldNotBeNull().ProjectionVersion.ShouldBe(ProjectionVersion.Current);
    }

    [IntegrationFact]
    public async Task AlertCounts_AreRebuiltFromTheArchive_OncePerEvent()
    {
        var database = await MigratedAsync("rebuild_counts");
        var raisedAt = new DateTimeOffset(2026, 11, 30, 23, 59, 0, TimeSpan.Zero);
        var raised = new Mo.AlertRaised(Guid.CreateVersion7(), Guid.CreateVersion7(), Mo.AlertType.Trend, Mo.AlertSeverity.Medium, raisedAt);
        var eventId = Guid.CreateVersion7();
        await InsightsIntegrationFixture.ProjectAsync(database, [(eventId, raised), (eventId, raised), (Guid.CreateVersion7(), new Co.TaskCompleted(Guid.CreateVersion7(), raised.CaseId, Guid.CreateVersion7(), raisedAt))]);

        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken, rebuild: true)).ShouldBe(0);

        (await InsightsIntegrationFixture.ScalarAsync(database, "select raised from alert_stats_daily where day = '2026-11-30' and severity = 'Medium'")).ShouldBe(1);
    }

    private async Task<CareBridge.BuildingBlocks.Testing.Containers.PostgresDatabase> MigratedAsync(string prefix)
    {
        var database = await fixture.CreateDatabaseAsync(prefix);
        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);
        return database;
    }
}
