using System.Diagnostics;
using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Features.RecordObservationBatch;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// <c>POST /api/v1/observations:batch</c>: up to 500 readings, all or nothing, in one transaction, under one
/// Idempotency-Key.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class RecordObservationBatchTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Batch_ValidItems_Returns200WithTheObservationsInRequestOrder()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var taken = DateTimeOffset.UtcNow.AddMinutes(-10);
        object[] items =
        [
            ObservationApi.Reading(caseId, 131m, taken, "8480-6", "mm[Hg]", "device"),
            ObservationApi.Reading(caseId, 84m, taken, "8462-4", "mm[Hg]", "device"),
            ObservationApi.Reading(caseId, 77m, taken, "8867-4", "/min", "device"),
        ];

        using var response = await ObservationApi.PostBatchAsync(client, items);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        var recorded = (await ObservationApi.ReadAsync<RecordObservationBatchResponse>(response)).Items;
        recorded.Select(observation => observation.Code).ShouldBe(["8480-6", "8462-4", "8867-4"]);
        recorded.Select(observation => observation.Value).ShouldBe([131m, 84m, 77m]);
        recorded.ShouldAllBe(observation => observation.CaseId == caseId);
        recorded.Select(observation => observation.RecordedAt).Distinct().Count().ShouldBe(1, "a batch is recorded at one instant");
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(3L);
    }

    [IntegrationFact]
    public async Task Batch_OneInvalidItem_Returns400ByItemAndStoresNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        object[] items =
        [
            ObservationApi.Reading(caseId, 72m),
            ObservationApi.Reading(caseId, 250m, code: "8462-4", unit: "mm[Hg]"),
            ObservationApi.Reading(caseId, 95m, code: "59408-5", unit: "percent"),
            ObservationApi.Reading(caseId, 74m),
        ];

        using var response = await ObservationApi.PostBatchAsync(client, items);

        var errors = await ObservationApi.ShouldBeValidationProblemAsync(response);
        errors.Keys.ShouldBe(["items[1].value", "items[2].unit"], ignoreOrder: true);
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(0L, "a batch is stored whole or not at all");
    }

    [IntegrationTheory]
    [InlineData(0)]
    [InlineData(RecordObservationBatchRequest.MaxItems + 1)]
    public async Task Batch_EmptyOrOverTheLimit_Returns400OnItems(int count)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await ObservationApi.PostBatchAsync(client, Enumerable.Range(0, count).Select(_ => (object)ObservationApi.Reading(caseId)));

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["items"]);
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(0L);
    }

    [IntegrationFact]
    public async Task Batch_WithoutItems_Returns400OnItems()
    {
        using var client = factory.CreateClient(Personas.Cora);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/observations:batch")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", ObservationApi.NewKey());

        using var response = await client.SendAsync(request, CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["items"]);
    }

    [IntegrationFact]
    public async Task Batch_SameKeyTwice_StoresOnceAndReplaysTheFirstResponse()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        object[] items = [ObservationApi.Reading(caseId, 72m), ObservationApi.Reading(caseId, 75m)];
        var key = ObservationApi.NewKey();

        using var first = await ObservationApi.PostBatchAsync(client, items, key);
        using var second = await ObservationApi.PostBatchAsync(client, items, key);

        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(2L);
    }

    [IntegrationFact]
    public async Task Batch_OfTheMaximumSize_IsStoredInOneTransactionInUnderOneSecond()
    {
        using var client = factory.CreateClient(Personas.Cora);

        // A first batch warms the host up (JIT, connection pool, Wolverine's generated code), so the timed one measures
        // ingestion alone.
        using (var warmUp = await ObservationApi.PostBatchAsync(client, Batch(Guid.CreateVersion7(), 50)))
        {
            warmUp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var caseId = Guid.CreateVersion7();
        var items = Batch(caseId, RecordObservationBatchRequest.MaxItems);

        var stopwatch = Stopwatch.StartNew();
        using var response = await ObservationApi.PostBatchAsync(client, items);
        stopwatch.Stop();

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(RecordObservationBatchRequest.MaxItems);

        // PostgreSQL stamps every row with the transaction that wrote it (xmin): one value means one transaction.
        (await ObservationApi.ScalarAsync(factory.Database, "select count(distinct xmin::text) from observations where case_id = @id", caseId))
            .ShouldBe(1L);
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1), "a batch of 500 is accepted in under a second (#69)");
    }

    /// <summary>A day of device readings for a case, one every few minutes, cycling through the vital signs.</summary>
    private static List<object> Batch(Guid caseId, int count)
    {
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        (string Code, string Unit, decimal Value)[] vitals =
        [
            ("8867-4", "/min", 72m),
            ("8480-6", "mm[Hg]", 128m),
            ("8462-4", "mm[Hg]", 82m),
            ("59408-5", "%", 96m),
        ];

        return
        [
            .. Enumerable.Range(0, count).Select(index =>
            {
                var (code, unit, value) = vitals[index % vitals.Length];
                return (object)ObservationApi.Reading(caseId, value + (index % 5), start.AddMinutes(index * 2), code, unit, "device");
            }),
        ];
    }
}
