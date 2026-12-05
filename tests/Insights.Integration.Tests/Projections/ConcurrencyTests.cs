using System.Diagnostics.Metrics;
using System.Globalization;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Insights.Api.Features.ProjectEvents;
using Insights.Api.Infrastructure.Telemetry;
using Insights.Integration.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Mo = Monitoring.Contracts;

namespace Insights.Integration.Tests.Projections;

/// <summary>
/// Many alert events of one UTC day and severity at once (#280): they all add to one <c>alert_stats_daily</c> row, which
/// a burst of alerts (the missed milestones of a few hundred cases, say) makes the hottest row of the projections. Each
/// event is counted exactly once, without a lost race, also when copies of it race each other, when it is redelivered,
/// and when the transaction that counted it rolls back.
/// </summary>
[Collection(InsightsIntegrationTestGroup.Name)]
public sealed class ConcurrencyTests(InsightsIntegrationFixture fixture)
{
    // Events at once: more than a consumer handles in parallel, and within the test server's 100 connections.
    private const int Alerts = 40;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task AlertEventsOfOneDayAndSeverity_ProjectedAtOnce_AreAllCounted_WithoutALostRace()
    {
        var database = await MigratedAsync("concurrent_counts");
        var day = new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

        // Every alert its own: the only row they share is the day's count, which the first creates, as it is for most of a
        // day under load. The others then all add to it at once.
        var events = Enumerable.Range(0, Alerts).Select(index => (Guid.CreateVersion7(), AlertEvent(index, day))).ToList();
        await InsightsIntegrationFixture.ProjectAsync(database, events.Take(1));

        var failures = await InsightsIntegrationFixture.ProjectConcurrentlyAsync(database, events[1..]);

        failures.ShouldBeEmpty(Describe(failures));
        (await CountsAsync(database, day)).ShouldBe(Expected(Alerts));
        (await InsightsIntegrationFixture.ScalarAsync(database, "select count(*) from event_archive")).ShouldBe(Alerts);
    }

    [IntegrationFact]
    public async Task AlertEventsOfOneDayAndSeverity_InRacingCopies_AndRedelivered_AreCountedOnce()
    {
        var database = await MigratedAsync("concurrent_copies");
        var day = new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);
        var events = Enumerable.Range(0, Alerts / 2).Select(index => (Guid.CreateVersion7(), AlertEvent(index, day))).ToList();

        // Two copies of every event at once (a duplicate publish handled by two listeners), then every event again (a
        // replay after the inbox forgot them).
        List<Exception> failures = [.. await InsightsIntegrationFixture.ProjectConcurrentlyAsync(database, [.. events, .. events])];
        failures.AddRange(await InsightsIntegrationFixture.ProjectConcurrentlyAsync(database, events));

        failures.ShouldBeEmpty(Describe(failures));
        (await CountsAsync(database, day)).ShouldBe(Expected(Alerts / 2));
        (await InsightsIntegrationFixture.ScalarAsync(database, "select count(*) from event_archive")).ShouldBe(Alerts / 2);
    }

    [IntegrationFact]
    public async Task AlertEvent_WhoseTransactionRollsBackAfterItWasCounted_IsCountedOnce_WhenRedelivered()
    {
        var database = await MigratedAsync("concurrent_rollback");
        var day = new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
        var eventId = Guid.CreateVersion7();
        var raised = AlertEvent(0, day);
        using var meters = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var projector = new EventProjector(TimeProvider.System, new InsightsMetrics(meters.GetRequiredService<IMeterFactory>()), NullLogger<EventProjector>.Instance);

        // The handler projected the event, then failed before Wolverine committed (the inbox row, the broker): the
        // transaction rolls back with the count in it, and the broker redelivers.
        await using (var db = InsightsIntegrationFixture.Open(database.ConnectionString))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken);
            (await projector.ProjectAsync(db, eventId, raised, CancellationToken)).ShouldBeTrue();
            await transaction.RollbackAsync(CancellationToken);
        }

        (await InsightsIntegrationFixture.ScalarAsync(database, "select count(*) from alert_stats_daily")).ShouldBe(0, "the rollback took the count with it");

        await InsightsIntegrationFixture.ProjectAsync(database, [(eventId, raised), (eventId, raised)]);

        (await CountsAsync(database, day)).ShouldBe(Expected(1));
    }

    [IntegrationFact]
    public async Task AlertEventsOfOneDayAndSeverity_OverTheBroker_AreAllCounted_AndNoneIsDeadLettered()
    {
        // A day of its own in the shared database, far from the other tests' days.
        var day = new DateTimeOffset(2001, 1, 1, 9, 0, 0, TimeSpan.Zero).AddDays(Random.Shared.Next(0, 3_650));
        var events = Enumerable.Range(0, Alerts).Select(index => (Guid.CreateVersion7(), AlertEvent(index, day))).ToList();

        await Task.WhenAll(events.Select(entry => fixture.SendAsync(entry.Item2, entry.Item1)));

        var ids = string.Join(", ", events.Select(entry => $"'{entry.Item1}'"));
        await Eventually.UntilAsync(
            async _ => await InsightsIntegrationFixture.ScalarAsync(
                fixture.Database,
                $"""
                select (select count(*) from wolverine.wolverine_incoming_envelopes where id in ({ids}) and status = 'Handled')
                     + (select count(*) from wolverine.wolverine_dead_letters where id in ({ids}))
                """) == Alerts,
            Timeout,
            $"the {Alerts} alert events are handled or dead-lettered",
            cancellationToken: CancellationToken);

        var deadLetters = await TextAsync(
            fixture.Database,
            $"select coalesce(string_agg(exception_type, ', '), '') from wolverine.wolverine_dead_letters where id in ({ids})");
        deadLetters.ShouldBeEmpty("no event is dead-lettered");
        (await InsightsIntegrationFixture.ScalarAsync(fixture.Database, $"select count(*) from event_archive where event_id in ({ids})")).ShouldBe(Alerts);
        (await CountsAsync(fixture.Database, day)).ShouldBe(Expected(Alerts));
    }

    // Raised, acknowledged, escalated and resolved in turn, all of High severity on the day: index 0 is raised.
    private static object AlertEvent(int index, DateTimeOffset day)
    {
        var at = day.AddSeconds(index);
        var (alertId, caseId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        const Mo.AlertType type = Mo.AlertType.MissedMilestone;
        const Mo.AlertSeverity severity = Mo.AlertSeverity.High;
        return (index % 4) switch
        {
            0 => new Mo.AlertRaised(alertId, caseId, type, severity, at),
            1 => new Mo.AlertAcknowledged(alertId, caseId, type, severity, at, at),
            2 => new Mo.AlertEscalated(alertId, caseId, type, severity, at, at),
            _ => new Mo.AlertResolved(alertId, caseId, type, severity, at, at),
        };
    }

    private static string Describe(IReadOnlyList<Exception> failures) =>
        failures.Count == 0
            ? "no projection lost a race"
            : $"{failures.Count} projections lost a race for the day's count: "
                + string.Join(", ", failures.GroupBy(failure => failure.GetType().Name).Select(group => $"{group.Count()} {group.Key}"))
                + $"; the first: {failures[0].Message} {failures[0].InnerException?.Message}";

    private static string Expected(int events) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"raised {(events + 3) / 4}, acknowledged {(events + 2) / 4}, escalated {(events + 1) / 4}, resolved {events / 4}");

    private static async Task<string> CountsAsync(PostgresDatabase database, DateTimeOffset day)
    {
        var where = string.Create(CultureInfo.InvariantCulture, $"where day = '{day:yyyy-MM-dd}' and severity = 'High'");
        var raised = await InsightsIntegrationFixture.ScalarAsync(database, $"select coalesce(sum(raised), 0) from alert_stats_daily {where}");
        var acknowledged = await InsightsIntegrationFixture.ScalarAsync(database, $"select coalesce(sum(acknowledged), 0) from alert_stats_daily {where}");
        var escalated = await InsightsIntegrationFixture.ScalarAsync(database, $"select coalesce(sum(escalated), 0) from alert_stats_daily {where}");
        var resolved = await InsightsIntegrationFixture.ScalarAsync(database, $"select coalesce(sum(resolved), 0) from alert_stats_daily {where}");
        return string.Create(CultureInfo.InvariantCulture, $"raised {raised}, acknowledged {acknowledged}, escalated {escalated}, resolved {resolved}");
    }

    private static async Task<string> TextAsync(PostgresDatabase database, string sql)
    {
        await using var connection = await database.OpenConnectionAsync(CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (string)(await command.ExecuteScalarAsync(CancellationToken))!;
    }

    private async Task<PostgresDatabase> MigratedAsync(string prefix)
    {
        var database = await fixture.CreateDatabaseAsync(prefix);
        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);
        return database;
    }
}
