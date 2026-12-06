using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Insights.Domain.Projections;
using Insights.Domain.Queries;
using Insights.Integration.Tests.Infrastructure;

namespace Insights.Integration.Tests.Messaging;

/// <summary>
/// Real contract events on the Service Bus emulator, consumed through the <c>insights</c> subscription of each topic:
/// archived, projected and served by the API; a redelivery with the same message id is archived once.
/// </summary>
[Collection(InsightsIntegrationTestGroup.Name)]
public sealed class BrokerConsumptionTests(InsightsIntegrationFixture fixture)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task EveryConsumedEventType_OnTheWire_IsArchived_AndOnTheCaseTimeline()
    {
        var events = ContractScenario.Generate(seed: 2026, cases: 1, DateTimeOffset.UtcNow);
        var caseId = (Guid)events[0].Event.GetType().GetProperty("CaseId")!.GetValue(events[0].Event)!;

        foreach (var (eventId, @event) in events)
        {
            await fixture.SendAsync(@event, eventId);
        }

        await Eventually.UntilAsync(
            async _ => await InsightsIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from event_archive where case_id = @id", caseId) == events.Count,
            Timeout,
            $"the {events.Count} events of case {caseId} are archived",
            cancellationToken: CancellationToken);

        using var omar = fixture.CreateClient(Personas.Omar);
        var timeline = await omar.GetFromJsonAsync<PagedResponse<TimelineEntry>>($"/api/v1/insights/cases/{caseId}/timeline?pageSize=100", Json, CancellationToken);
        timeline.ShouldNotBeNull().Items.Count.ShouldBe(events.Count);
        (await InsightsIntegrationFixture.ScalarAsync(
            fixture.Database,
            "select count(*) from event_archive a join wolverine.wolverine_incoming_envelopes i on i.id = a.event_id where a.case_id = @id",
            caseId)).ShouldBe(events.Count, "the archive's event id is the message id the inbox keeps");
    }

    [IntegrationFact]
    public async Task SameMessage_Redelivered_IsArchivedAndCountedOnce()
    {
        var raised = new Monitoring.Contracts.AlertRaised(
            Guid.CreateVersion7(), Guid.CreateVersion7(), Monitoring.Contracts.AlertType.Threshold, Monitoring.Contracts.AlertSeverity.Critical, DateTimeOffset.UtcNow);
        var messageId = Guid.CreateVersion7();

        await fixture.SendAsync(raised, messageId);
        await fixture.SendAsync(raised, messageId);

        await Eventually.UntilAsync(
            async _ => await InsightsIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from case_timeline where case_id = @id", raised.CaseId) == 1,
            Timeout,
            "the alert is on the timeline",
            cancellationToken: CancellationToken);
        await Eventually.UntilAsync(
            async _ => await InsightsIntegrationFixture.ScalarAsync(
                fixture.Database, $"select count(*) from wolverine.wolverine_incoming_envelopes where id = '{messageId}' and status = 'Handled'") == 1,
            Timeout,
            "the message is handled",
            cancellationToken: CancellationToken);

        (await InsightsIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from event_archive where case_id = @id", raised.CaseId)).ShouldBe(1);
        (await InsightsIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from alert_state where case_id = @id", raised.CaseId)).ShouldBe(1);
    }

    [IntegrationFact]
    public async Task AlertRaised_FromABackDatedReading_OverTheBroker_CountsOnTheReadingsDay()
    {
        // The demo generator's history (#306): monitoring raises the alert now, from a reading taken 12 days ago.
        var now = DateTimeOffset.UtcNow;
        var takenAt = now.AddDays(-12);
        var raised = new Monitoring.Contracts.AlertRaised(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Monitoring.Contracts.AlertType.Threshold,
            Monitoring.Contracts.AlertSeverity.Low,
            now,
            "threshold.heart-rate",
            1,
            Guid.CreateVersion7(),
            EffectiveAt: takenAt);
        var readingDayBefore = await RaisedLowOnAsync(takenAt);
        var todayBefore = await RaisedLowOnAsync(now);

        await fixture.SendAsync(raised, Guid.CreateVersion7());

        await Eventually.UntilAsync(
            async _ => await InsightsIntegrationFixture.ScalarAsync(fixture.Database, "select count(*) from alert_state where case_id = @id", raised.CaseId) == 1,
            Timeout,
            "the alert is projected",
            cancellationToken: CancellationToken);
        (await RaisedLowOnAsync(takenAt)).ShouldBe(readingDayBefore + 1, "the alert counts on the day of its reading");
        (await RaisedLowOnAsync(now)).ShouldBe(todayBefore, "not on the day monitoring raised it");
        (await InsightsIntegrationFixture.ScalarAsync(
            fixture.Database,
            "select count(*) from event_archive where case_id = @id and (payload ->> 'effectiveAt')::timestamptz < (payload ->> 'raisedAt')::timestamptz",
            raised.CaseId)).ShouldBe(1, "the archive keeps the reading's time, so a rebuild counts the alert on the same day");
    }

    [IntegrationFact]
    public async Task Dashboard_OverTheBroker_IsWhatTheArchiveSays()
    {
        var events = ContractScenario.Generate(seed: 99, cases: 3, DateTimeOffset.UtcNow);
        foreach (var (eventId, @event) in events)
        {
            await fixture.SendAsync(@event, eventId);
        }

        var ids = events.Select(entry => entry.EventId).ToList();
        await Eventually.UntilAsync(
            async _ => await InsightsIntegrationFixture.ScalarAsync(
                fixture.Database, $"select count(*) from event_archive where event_id in ({string.Join(", ", ids.Select(id => $"'{id}'"))})") == ids.Count,
            Timeout,
            "every event is archived",
            cancellationToken: CancellationToken);

        using var cora = fixture.CreateClient(Personas.Cora);
        var dashboard = (await cora.GetFromJsonAsync<DashboardSummary>("/api/v1/insights/dashboard", Json, CancellationToken)).ShouldNotBeNull();
        dashboard.ShouldBe(InsightsReadModels.Dashboard(await OracleAsync(), dashboard.AsOf));
    }

    private Task<long> RaisedLowOnAsync(DateTimeOffset instant) =>
        InsightsIntegrationFixture.ScalarAsync(
            fixture.Database,
            $"select coalesce(sum(raised), 0) from alert_stats_daily where day = '{AlertDayStats.DayOf(instant):yyyy-MM-dd}' and severity = 'Low'");

    private async Task<ProjectionState> OracleAsync()
    {
        await using var db = InsightsIntegrationFixture.Open(fixture.Database.ConnectionString);
        var state = new ProjectionState();
        foreach (var record in db.EventArchive)
        {
            state.Apply(Api.Infrastructure.Projections.ProjectionRebuilder.ToArchivedEvent(record));
        }

        return state;
    }
}
