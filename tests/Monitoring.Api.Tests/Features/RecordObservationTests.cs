using System.Net;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Tests.Features;

/// <summary><c>POST /api/v1/observations</c>: one reading, checked against its type, stored once per Idempotency-Key.</summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class RecordObservationTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task Record_ValidReading_Returns201WithTheObservation()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var effectiveAt = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(-3), TimeSpan.Zero).ToOffset(TimeSpan.FromHours(-5));

        using var response = await ObservationApi.PostAsync(
            client, ObservationApi.Reading(caseId, 128.50m, effectiveAt, code: "8480-6", unit: "mm[Hg]", source: "device"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        var recorded = await ObservationApi.ReadAsync<ObservationResponse>(response);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe($"/api/v1/observations/{recorded.Id}");
        recorded.CaseId.ShouldBe(caseId);
        recorded.Code.ShouldBe("8480-6");
        recorded.Display.ShouldBe("Systolic blood pressure");
        recorded.Value.ShouldBe(128.5m);
        recorded.Unit.ShouldBe("mm[Hg]");
        recorded.EffectiveAt.ShouldBe(effectiveAt);
        recorded.EffectiveAt.Offset.ShouldBe(TimeSpan.Zero, "stored and returned in UTC");
        recorded.Source.ShouldBe(ObservationSource.Device);
        recorded.RecordedAt.ShouldBeGreaterThan(effectiveAt);
    }

    [IntegrationFact]
    public async Task Record_ThenGet_ReturnsTheSameRepresentation()
    {
        using var client = factory.CreateClient(Personas.DrLee);

        // Sub-microsecond ticks and a value with fewer decimals than the column: neither may change between the two.
        var effectiveAt = DateTimeOffset.UtcNow.AddMinutes(-30).AddTicks(7);
        var recorded = await ObservationApi.RecordAsync(client, ObservationApi.Reading(Guid.CreateVersion7(), 37.6m, effectiveAt, "8310-5", "Cel"));

        using var response = await client.GetAsync($"/api/v1/observations/{recorded.Id}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(CancellationToken);
        (await ObservationApi.ReadAsync<ObservationResponse>(response)).ShouldBe(recorded);
        body.ShouldContain("\"value\":37.6,");
    }

    [IntegrationFact]
    public async Task Record_ValueWithTrailingZeros_IsReturnedWithoutThem()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var recorded = await ObservationApi.RecordAsync(client, ObservationApi.Reading(Guid.CreateVersion7(), 72.00m));
        using var response = await client.GetAsync($"/api/v1/observations/{recorded.Id}", CancellationToken);

        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("\"value\":72,");
    }

    [IntegrationTheory]
    [InlineData("8867-4", "/min", 19.99)]
    [InlineData("8867-4", "/min", 300.01)]
    [InlineData("8480-6", "mm[Hg]", 301)]
    [InlineData("8462-4", "mm[Hg]", 19)]
    [InlineData("59408-5", "%", 101)]
    [InlineData("29463-7", "kg", 0)]
    [InlineData("2339-0", "mg/dL", 650)]
    [InlineData("8310-5", "Cel", 98.6)]
    public async Task Record_ImplausibleValue_Returns400OnValue(string code, string unit, double value)
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await ObservationApi.PostAsync(client, ObservationApi.Reading(caseId, (decimal)value, code: code, unit: unit));

        var errors = await ObservationApi.ShouldBeValidationProblemAsync(response);
        errors.Keys.ShouldBe(["value"]);
        errors["value"].Single().ShouldContain("plausible");
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(0L);
    }

    [IntegrationTheory]
    [InlineData("8867-4", "bpm")]
    [InlineData("8480-6", "mmHg")]
    [InlineData("8310-5", "°C")]
    [InlineData("8310-5", "cel")]
    [InlineData("2339-0", "mmol/L")]
    [InlineData("29463-7", "[lb_av]")]
    public async Task Record_UnitThatIsNotTheCodesUcumUnit_Returns400OnUnit(string code, string unit)
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await ObservationApi.PostAsync(client, ObservationApi.Reading(Guid.CreateVersion7(), 40m, code: code, unit: unit));

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["unit"]);
    }

    [IntegrationFact]
    public async Task Record_UnknownCode_Returns400OnCode()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await ObservationApi.PostAsync(client, ObservationApi.Reading(Guid.CreateVersion7(), code: "2708-6", unit: "%"));

        var errors = await ObservationApi.ShouldBeValidationProblemAsync(response);
        errors.Keys.ShouldBe(["code"]);
        errors["code"].Single().ShouldContain("59408-5");
    }

    [IntegrationTheory]
    [InlineData(6)]
    [InlineData(60 * 24)]
    public async Task Record_EffectiveTimeInTheFuture_Returns400OnEffectiveAt(int minutesAhead)
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await ObservationApi.PostAsync(
            client, ObservationApi.Reading(Guid.CreateVersion7(), effectiveAt: DateTimeOffset.UtcNow.AddMinutes(minutesAhead)));

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["effectiveAt"]);
    }

    [IntegrationFact]
    public async Task Record_EffectiveTimeWithinTheClockSkew_IsAccepted()
    {
        using var client = factory.CreateClient(Personas.Cora);

        // A device clock a few minutes ahead of the server's.
        await ObservationApi.RecordAsync(client, ObservationApi.Reading(Guid.CreateVersion7(), effectiveAt: DateTimeOffset.UtcNow.AddMinutes(3)));
    }

    [IntegrationFact]
    public async Task Record_EffectiveTimeOverAYearAgo_Returns400OnEffectiveAt()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await ObservationApi.PostAsync(
            client, ObservationApi.Reading(Guid.CreateVersion7(), effectiveAt: DateTimeOffset.UtcNow.AddDays(-366)));

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["effectiveAt"]);
    }

    [IntegrationFact]
    public async Task Record_SeveralProblems_ListsEveryField()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var body = ObservationApi.Reading(Guid.Empty, 1_000m, DateTimeOffset.UtcNow.AddDays(2));

        using var response = await ObservationApi.PostAsync(client, body);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["caseId", "value", "effectiveAt"], ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task Record_MissingFields_Returns400ForEach()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await ObservationApi.PostAsync(client, new { });

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys
            .ShouldBe(["caseId", "code", "value", "unit", "effectiveAt", "source"], ignoreOrder: true);
    }

    [IntegrationTheory]
    [InlineData("""{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "code": "8867-4", "value": 72, "unit": "/min", "effectiveAt": "2026-01-01T00:00:00Z", "source": "sensor" }""")]
    [InlineData("""{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "code": "8867-4", "value": 72, "unit": "/min", "effectiveAt": "2026-01-01T00:00:00Z", "source": 1 }""")]
    [InlineData("""{ "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90", "code": "8867-4", "value": 72, "unit": "/min", "effectiveAt": "yesterday", "source": "manual" }""")]
    public async Task Record_MalformedJson_Returns400(string json)
    {
        using var client = factory.CreateClient(Personas.Cora);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/observations")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", ObservationApi.NewKey());

        using var response = await client.SendAsync(request, CancellationToken);

        await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [IntegrationFact]
    public async Task Record_WithoutIdempotencyKey_Returns400AndStoresNothing()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await ObservationApi.PostAsync(client, ObservationApi.Reading(caseId), idempotencyKey: string.Empty);

        (await ObservationApi.ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetRawText().ShouldContain("Idempotency-Key");
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(0L);
    }

    [IntegrationFact]
    public async Task Record_SameKeyTwice_StoresOnceAndReplaysTheFirstResponse()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var body = ObservationApi.Reading(caseId);
        var key = ObservationApi.NewKey();

        using var first = await ObservationApi.PostAsync(client, body, key);
        using var second = await ObservationApi.PostAsync(client, body, key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        (await ObservationApi.ReadAsync<ObservationResponse>(second)).ShouldBe(await ObservationApi.ReadAsync<ObservationResponse>(first));
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task Record_SameKeyWithAnotherBody_Returns422()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var key = ObservationApi.NewKey();

        using var first = await ObservationApi.PostAsync(client, ObservationApi.Reading(caseId, 72m), key);
        using var second = await ObservationApi.PostAsync(client, ObservationApi.Reading(caseId, 73m), key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        await ObservationApi.ShouldBeProblemAsync(second, HttpStatusCode.UnprocessableEntity);
        (await ObservationApi.CountAsync(factory.Database, caseId)).ShouldBe(1L);
    }

    [IntegrationFact]
    public async Task Record_StoresTheCallerAsCreator()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var recorded = await ObservationApi.RecordAsync(client, ObservationApi.Reading(Guid.CreateVersion7()));

        var createdBy = await ObservationApi.ScalarAsync(factory.Database, "select created_by from observations where id = @id", recorded.Id);
        createdBy.ShouldBe(Personas.Cora.Subject);
    }
}
