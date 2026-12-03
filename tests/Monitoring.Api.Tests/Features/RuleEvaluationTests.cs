using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using CareBridge.BuildingBlocks.Testing.Waiting;
using Monitoring.Api.Features.EvaluateRules;
using Monitoring.Api.Features.RecordObservationBatch;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Rules;
using Wolverine.Tracking;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// The evaluation pipeline (#70) on the real host and a real PostgreSQL: ingestion stages one
/// <see cref="EvaluateObservationRules"/> per request in the outbox, the durable local queue runs it after the request has
/// answered, and the hits reach the <see cref="IRuleHitHandler"/> port. Every reading is synthetic.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class RuleEvaluationTests(MonitoringApiFactory factory)
{
    private const string WeightCode = "29463-7";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Batch_HeartFailureWeek_RaisesTheWeightGainTrendWithinABoundedWait()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var week = HeartFailureWeek(caseId);

        var recorded = await RecordBatchAsync(client, week);

        var hits = await factory.RuleHits.WaitForAsync(caseId, found => found.Count >= 2, "the weight gain of days 5 and 6 should raise two hits");
        hits.Count.ShouldBe(2);
        hits.ShouldAllBe(hit => hit.Rule.Id == "trend.weight-gain" && hit.Rule.Version == 1 && hit.Severity == Severity.High);
        hits.ShouldAllBe(hit => hit.CaseId == caseId && hit.ObservationType.Code == WeightCode);
        hits.Select(hit => hit.ObservationId).ShouldBe([recorded[5].Id, recorded[6].Id], ignoreOrder: true);

        var lastDay = hits.Single(hit => hit.ObservationId == recorded[6].Id);
        lastDay.Evidence.Change.ShouldBe(2.2m);
        lastDay.Evidence.Limit.ShouldBe(2m);
        lastDay.Evidence.Readings.Select(reading => (reading.ObservationId, reading.Value))
            .ShouldBe([(recorded[4].Id, 83.5m), (recorded[6].Id, 85.7m)]);
        var window = lastDay.Evidence.Window.ShouldNotBeNull();
        window.End.ShouldBe(recorded[6].EffectiveAt);
        window.Duration.ShouldBe(TimeSpan.FromHours(48));
    }

    [IntegrationFact]
    public async Task Batches_OutOfOrder_RaiseTheSameHitsAsOneBatchInOrder()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var week = HeartFailureWeek(caseId);

        // The last three days arrive first (a device that synchronises late), the first four afterwards.
        var late = await RecordBatchAsync(client, week[4..]);
        await factory.RuleHits.WaitForAsync(caseId, found => found.Count >= 1, "the last day rises 2.2 kg over day 4");
        var early = await RecordBatchAsync(client, week[..4]);

        var hits = await factory.RuleHits.WaitForAsync(caseId, found => found.Count >= 2, "day 5 rises 2.2 kg over day 3, which arrived later");
        hits.Select(hit => hit.ObservationId).ShouldBe([late[2].Id, late[1].Id], "day 6 on the first request, day 5 on the second");
        hits[1].Evidence.Readings[0].ObservationId.ShouldBe(early[3].Id, "the baseline of day 5 is day 3's weight");
        hits.ShouldAllBe(hit => hit.Severity == Severity.High);
    }

    [IntegrationFact]
    public async Task Record_SystolicInTheCriticalBand_RaisesTheThresholdHit()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        var recorded = await ObservationApi.RecordAsync(client, ObservationApi.Reading(caseId, 185m, code: "8480-6", unit: "mm[Hg]"));

        var hit = (await factory.RuleHits.WaitForAsync(caseId, found => found.Count > 0, "185 mm[Hg] is above 180")).ShouldHaveSingleItem();
        hit.Rule.ToString().ShouldBe("threshold.systolic-blood-pressure v1");
        hit.Severity.ShouldBe(Severity.Critical);
        hit.ObservationId.ShouldBe(recorded.Id);
        hit.Evidence.Limit.ShouldBe(180m);
        hit.Evidence.Readings.ShouldHaveSingleItem().ObservationId.ShouldBe(recorded.Id);
    }

    [IntegrationFact]
    public async Task Record_DoesNotWaitForTheRules()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using (factory.RuleHits.Hold(caseId))
        {
            // The port cannot return for this case, yet the request answers: the rules run after the commit, on the queue.
            using var response = await ObservationApi.PostAsync(client, ObservationApi.Reading(caseId, 45m));
            response.StatusCode.ShouldBe(HttpStatusCode.Created);

            await Eventually.UntilAsync(
                _ => Task.FromResult(factory.RuleHits.IsWaiting(caseId)),
                TimeSpan.FromSeconds(30),
                "the evaluation should reach the port after the request answered",
                cancellationToken: CancellationToken);
            factory.RuleHits.For(caseId).ShouldBeEmpty();
        }

        var hit = (await factory.RuleHits.WaitForAsync(caseId, found => found.Count > 0, "the held hit is released")).ShouldHaveSingleItem();
        hit.Rule.Id.ShouldBe("threshold.heart-rate");
        hit.Severity.ShouldBe(Severity.High);
    }

    [IntegrationFact]
    public async Task Batch_StagesOneEvaluationForAllItsObservations()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        object[] items =
        [
            ObservationApi.Reading(caseId, 72m),
            ObservationApi.Reading(caseId, 96m, code: "59408-5", unit: "%"),
            ObservationApi.Reading(caseId, 36.8m, code: "8310-5", unit: "Cel"),
        ];

        var (response, session) = await factory.TrackAsync(() => ObservationApi.PostBatchAsync(client, items));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var recorded = (await ObservationApi.ReadAsync<RecordObservationBatchResponse>(response)).Items;
        session.Sent.MessagesOf<EvaluateObservationRules>().ShouldHaveSingleItem().ObservationIds
            .ShouldBe(recorded.Select(observation => observation.Id));
        session.Executed.MessagesOf<EvaluateObservationRules>().ShouldHaveSingleItem();
        factory.RuleHits.For(caseId).ShouldBeEmpty("every reading is in its normal range");
    }

    [IntegrationFact]
    public async Task RefusedBatch_StagesNoEvaluation()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        object[] items = [ObservationApi.Reading(caseId, 185m, code: "8480-6", unit: "mm[Hg]"), ObservationApi.Reading(caseId, 500m)];

        var (response, session) = await factory.TrackAsync(() => ObservationApi.PostBatchAsync(client, items));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        session.Sent.MessagesOf<EvaluateObservationRules>().ShouldBeEmpty();
        factory.RuleHits.For(caseId).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task Replay_StagesNoEvaluation()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var body = ObservationApi.Reading(Guid.CreateVersion7(), 130m);
        var key = ObservationApi.NewKey();
        using (var first = await ObservationApi.PostAsync(client, body, key))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var (replay, session) = await factory.TrackAsync(() => ObservationApi.PostAsync(client, body, key));

        replay.StatusCode.ShouldBe(HttpStatusCode.Created);
        session.Sent.MessagesOf<EvaluateObservationRules>().ShouldBeEmpty("a replay stores nothing, so there is nothing new to evaluate");
    }

    /// <summary>
    /// The heart-failure patient's week of morning weights, oldest first, ending yesterday: 82.4 kg, 0.2 kg more on odd
    /// days, and 1.1 kg more each day over the last three (the same series as Monitoring.Domain.Tests' HeartFailureWeek).
    /// </summary>
    private static Dictionary<string, object?>[] HeartFailureWeek(Guid caseId)
    {
        var lastDay = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        return
        [
            .. Enumerable.Range(0, 7).Select(day =>
            {
                var at = new DateTimeOffset(lastDay.AddDays(day - 6).ToDateTime(new TimeOnly(7, 5)), TimeSpan.Zero);
                var kilograms = 82.4m + (day % 2 * 0.2m) + (Math.Max(0, day - 3) * 1.1m);
                return ObservationApi.Reading(caseId, kilograms, at, WeightCode, "kg", "device");
            }),
        ];
    }

    private static async Task<IReadOnlyList<ObservationResponse>> RecordBatchAsync(HttpClient client, IEnumerable<object> items)
    {
        using var response = await ObservationApi.PostBatchAsync(client, items);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await ObservationApi.ReadAsync<RecordObservationBatchResponse>(response)).Items;
    }
}
