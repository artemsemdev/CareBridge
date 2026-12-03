using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Features.RecordObservationBatch;
using Monitoring.Api.Tests.Infrastructure;
using Published = Monitoring.Contracts;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// The integration events ingestion stages in the outbox: one <c>observation-recorded</c> per stored observation, none
/// for a refused request or a replay. The transport is stubbed; Monitoring.Integration.Tests delivers the same event
/// through the Service Bus emulator.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class PublishedEventsTests(MonitoringApiFactory factory)
{
    [IntegrationFact]
    public async Task Record_PublishesObservationRecorded()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        var (recorded, session) = await factory.TrackAsync(() => ObservationApi.RecordAsync(client, ObservationApi.Reading(caseId)));

        session.SentEvents<Published.ObservationRecorded>().ShouldHaveSingleItem()
            .ShouldBe(new Published.ObservationRecorded(recorded.Id, caseId, "8867-4", recorded.EffectiveAt, recorded.RecordedAt));
    }

    [IntegrationFact]
    public async Task Batch_PublishesOneEventPerObservation()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        object[] items =
        [
            ObservationApi.Reading(caseId, 96m, code: "59408-5", unit: "%"),
            ObservationApi.Reading(caseId, 88m),
        ];

        var (response, session) = await factory.TrackAsync(() => ObservationApi.PostBatchAsync(client, items));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var recorded = (await ObservationApi.ReadAsync<RecordObservationBatchResponse>(response)).Items;
        session.SentEvents<Published.ObservationRecorded>()
            .Select(sent => (sent.ObservationId, sent.ObservationCode))
            .ShouldBe(recorded.Select(observation => (observation.Id, observation.Code)), ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task RefusedBatch_PublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        object[] items = [ObservationApi.Reading(caseId), ObservationApi.Reading(caseId, 500m)];

        var (response, session) = await factory.TrackAsync(() => ObservationApi.PostBatchAsync(client, items));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        session.SentEvents().ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task Replay_PublishesNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var body = ObservationApi.Reading(Guid.CreateVersion7());
        var key = ObservationApi.NewKey();
        using (var first = await ObservationApi.PostAsync(client, body, key))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var (replay, session) = await factory.TrackAsync(() => ObservationApi.PostAsync(client, body, key));

        replay.StatusCode.ShouldBe(HttpStatusCode.Created);
        session.SentEvents().ShouldBeEmpty();
    }
}
