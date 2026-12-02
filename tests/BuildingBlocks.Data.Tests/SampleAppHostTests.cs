using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Data.Sample.Persistence;

namespace BuildingBlocks.Data.Tests;

/// <summary>
/// Starts tests/Data.Sample/Data.Sample.AppHost, which wires the sample context with the same
/// <c>AddCareBridgeContext</c> helper as the real AppHost, and checks the acceptance criterion of #38: the migrator
/// finishes with exit code 0 before the API starts, and the API then serves rows from the migrated table.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SampleAppHostTests(ITestOutputHelper output)
{
    private const string Api = "data-sample";
    private const string Migrator = "data-sample-migrator";
    private const string Database = "data-sample-db";

    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task Migrator_FinishesBeforeTheApiStarts_AndTheApiReadsTheMigratedTable()
    {
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        startup.CancelAfter(StartupTimeout);

        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Data_Sample_AppHost>(startup.Token);
        await using var app = await appHost.BuildAsync(startup.Token);

        // Record every state change, in publication order, from before the start.
        var events = new ConcurrentQueue<(string Resource, string? State, int? ExitCode)>();
        using var stopWatching = new CancellationTokenSource();
        var watcher = Task.Run(
            async () =>
            {
                await foreach (var resourceEvent in app.ResourceNotifications.WatchAsync(stopWatching.Token))
                {
                    events.Enqueue((resourceEvent.Resource.Name, resourceEvent.Snapshot.State?.Text, resourceEvent.Snapshot.ExitCode));
                }
            },
            CancellationToken.None);

        await app.StartAsync(startup.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync(Api, startup.Token);

        await stopWatching.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => watcher);

        var timeline = events.Where(e => e.Resource is Api or Migrator or Database).Distinct().ToList();
        foreach (var (resource, state, exitCode) in timeline)
        {
            output.WriteLine($"{resource,-22} {state,-12} exit={exitCode?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        }

        // The migrator ran to completion successfully...
        app.ResourceNotifications.TryGetCurrentState(Migrator, out var migrator).ShouldBeTrue();
        migrator.Snapshot.State?.Text.ShouldBe(KnownResourceStates.Finished);
        migrator.Snapshot.ExitCode.ShouldBe(0);

        // ...before the API was started. Aspire first reports every resource as Starting, then the API Waiting on its
        // dependencies; its process runs only after the migrator has Finished.
        var apiWaiting = timeline.FindIndex(e => e.Resource == Api && e.State == KnownResourceStates.Waiting);
        var migratorFinished = timeline.FindIndex(e => e.Resource == Migrator && e.State == KnownResourceStates.Finished);
        var apiRunning = timeline.FindIndex(e => e.Resource == Api && e.State == KnownResourceStates.Running);
        apiWaiting.ShouldBeGreaterThanOrEqualTo(0);
        migratorFinished.ShouldBeGreaterThan(apiWaiting, "the API must wait for the migrator");
        apiRunning.ShouldBeGreaterThan(migratorFinished, "the API must not run before the migrator has finished");

        // The event order above is the proof. Timestamps only back it up loosely: DCP records the migrator's stop time
        // asynchronously and the API's start time at a coarser precision, so on a busy CI runner the API's start can
        // read a few milliseconds before the migrator's stop although Aspire started it only after the Finished event.
        app.ResourceNotifications.TryGetCurrentState(Api, out var api).ShouldBeTrue();
        api.Snapshot.StartTimeStamp.ShouldNotBeNull().ShouldBeGreaterThan(migrator.Snapshot.StartTimeStamp.ShouldNotBeNull());

        // The API serves the rows that the migrator's seeder wrote into the migrated table.
        using var client = app.CreateHttpClient(Api, "http");
        var items = await client.GetFromJsonAsync<List<SampleItemDto>>(new Uri("/sample-items", UriKind.Relative), startup.Token);

        items.ShouldNotBeNull().Select(item => item.Name).ShouldBe(
            SampleSeeder.Items.OrderBy(item => item.DueAt).Select(item => item.Name));
        items.ShouldAllBe(item => item.DueAt.Offset == TimeSpan.Zero);
    }

    private sealed record SampleItemDto(Guid Id, string Name, DateTimeOffset DueAt);
}
