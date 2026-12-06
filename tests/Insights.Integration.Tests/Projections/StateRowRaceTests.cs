using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Containers;
using Insights.Integration.Tests.Infrastructure;
using Cm = CareManagement.Contracts;

namespace Insights.Integration.Tests.Projections;

/// <summary>
/// Events about one case, alert, task, milestone or appointment, projected at once (#318): they arrive on different
/// topics, so different listeners handle them in parallel, and the first of them creates the entity's state row. Intake
/// is the common case: care management opens the case and activates its plan in one transaction, so <c>case-opened</c>
/// and <c>case-status-changed</c> (Open to Active) leave its outbox together and both create the case's
/// <c>case_state</c> row. Every event is projected at the first attempt, without a lost race, and the rows are the ones a
/// serial order gives.
/// </summary>
[Collection(InsightsIntegrationTestGroup.Name)]
public sealed class StateRowRaceTests(InsightsIntegrationFixture fixture)
{
    // Three events per case, all at once: within the test server's 100 connections.
    private const int Intakes = 12;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task IntakeEvents_OfOneCase_ProjectedAtOnce_CreateOneCaseRow_WithoutALostRace()
    {
        var database = await MigratedAsync("race_intake");
        var now = DateTimeOffset.UtcNow;

        // What intake publishes, at the same instant: the case opened, its plan activated, the case moved to Active.
        var events = Enumerable.Range(0, Intakes).SelectMany(_ => Intake(now)).ToList();

        var failures = await InsightsIntegrationFixture.ProjectConcurrentlyAsync(database, events);

        failures.ShouldBeEmpty(Describe(failures));
        (await InsightsIntegrationFixture.ScalarAsync(database, "select count(*) from event_archive")).ShouldBe(events.Count);
        (await InsightsIntegrationFixture.ScalarAsync(
            database,
            "select count(*) from case_state where status = 'Active' and discharged_on is not null and opened_at is not null"))
            .ShouldBe(Intakes, "each case has one row, with the facts of both case events");
        (await InsightsIntegrationFixture.ChecksumAsync(database)).ShouldBe(await SerialChecksumAsync("race_intake_serial", events));
    }

    [IntegrationFact]
    public async Task EveryEvent_OfACaseHistory_ProjectedAtOnce_GivesTheRowsOfASerialOrder_WithoutALostRace()
    {
        var database = await MigratedAsync("race_history");
        var now = DateTimeOffset.UtcNow;

        // One case at a time, every event of its history at once: each state row of the case is created and changed by
        // several events racing each other.
        var histories = Enumerable.Range(0, 4).Select(seed => ContractScenario.Generate(seed: 318 + seed, cases: 1, now)).ToList();
        List<Exception> failures = [];
        foreach (var history in histories)
        {
            failures.AddRange(await InsightsIntegrationFixture.ProjectConcurrentlyAsync(database, history));
        }

        failures.ShouldBeEmpty(Describe(failures));
        (await InsightsIntegrationFixture.ChecksumAsync(database)).ShouldBe(await SerialChecksumAsync("race_history_serial", [.. histories.SelectMany(history => history)]));
    }

    private static IEnumerable<(Guid EventId, object Event)> Intake(DateTimeOffset now)
    {
        var caseId = Guid.CreateVersion7();
        var discharged = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);
        yield return (Guid.CreateVersion7(), new Cm.CaseOpened(caseId, discharged, now));
        yield return (Guid.CreateVersion7(), new Cm.CarePlanActivated(
            Guid.CreateVersion7(),
            caseId,
            "general",
            1,
            [new Cm.PlannedMilestone(Guid.CreateVersion7(), "follow-up-call", Cm.MilestoneKind.PhoneCall, discharged.AddDays(2))],
            now));
        yield return (Guid.CreateVersion7(), new Cm.CaseStatusChanged(caseId, Cm.CaseStatus.Active, Cm.CaseStatus.Open, now));
    }

    private static string Describe(IReadOnlyList<Exception> failures) =>
        failures.Count == 0
            ? "no projection lost a race"
            : $"{failures.Count} projections lost a race for a state row: "
                + string.Join(", ", failures.GroupBy(failure => failure.GetType().Name).Select(group => $"{group.Count()} {group.Key}"))
                + $"; the first: {failures[0].Message} {failures[0].InnerException?.Message}";

    private async Task<string> SerialChecksumAsync(string prefix, IReadOnlyList<(Guid EventId, object Event)> events)
    {
        var serial = await MigratedAsync(prefix);
        await InsightsIntegrationFixture.ProjectAsync(serial, events);
        return await InsightsIntegrationFixture.ChecksumAsync(serial);
    }

    private async Task<PostgresDatabase> MigratedAsync(string prefix)
    {
        var database = await fixture.CreateDatabaseAsync(prefix);
        (await InsightsIntegrationFixture.MigrateAsync(database.ConnectionString, CancellationToken)).ShouldBe(0);
        return database;
    }
}
