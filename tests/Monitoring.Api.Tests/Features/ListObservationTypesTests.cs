using System.Net;
using System.Text.Json;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Tests.Infrastructure;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Tests.Features;

/// <summary><c>GET /api/v1/observation-types</c>: the observation catalog with the bands and criteria of its rules.</summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class ListObservationTypesTests(MonitoringApiFactory factory)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_ReturnsEveryTypeWithItsUnitAndPlausibleRange()
    {
        var items = await ListAsync();

        items.Select(item => item.GetProperty("code").GetString()).ShouldBe(ObservationType.All.Select(type => type.Code));
        foreach (var type in ObservationType.All)
        {
            var item = items.Single(candidate => candidate.GetProperty("code").GetString() == type.Code);
            item.GetProperty("display").GetString().ShouldBe(type.Display);
            item.GetProperty("unit").GetString().ShouldBe(type.Unit);
            item.GetProperty("plausibleRange").GetProperty("minimum").GetDecimal().ShouldBe(type.Minimum);
            item.GetProperty("plausibleRange").GetProperty("maximum").GetDecimal().ShouldBe(type.Maximum);
        }
    }

    [IntegrationFact]
    public async Task List_SystolicBloodPressure_HasItsBandsMostSevereFirst()
    {
        var systolic = (await ListAsync()).Single(item => item.GetProperty("code").GetString() == "8480-6");

        var rule = systolic.GetProperty("thresholdRule");
        rule.GetProperty("id").GetString().ShouldBe("threshold.systolic-blood-pressure");
        rule.GetProperty("version").GetInt32().ShouldBe(1);
        rule.GetProperty("bands").EnumerateArray()
            .Select(band => (band.GetProperty("severity").GetString(), band.GetProperty("direction").GetString(), band.GetProperty("limit").GetDecimal()))
            .ShouldBe([("critical", "above", 180m), ("high", "above", 160m), ("medium", "above", 140m)]);
        rule.GetProperty("normalRange").GetProperty("maximum").GetDecimal().ShouldBe(140m);
        systolic.GetProperty("trendRules").GetArrayLength().ShouldBe(0);
    }

    [IntegrationFact]
    public async Task List_BodyWeight_HasTheWeightGainTrendAndNoThresholdRule()
    {
        var weight = (await ListAsync()).Single(item => item.GetProperty("code").GetString() == "29463-7");

        weight.GetProperty("thresholdRule").ValueKind.ShouldBe(JsonValueKind.Null);
        var trend = weight.GetProperty("trendRules").EnumerateArray().ShouldHaveSingleItem();
        trend.GetProperty("id").GetString().ShouldBe("trend.weight-gain");
        trend.GetProperty("criteria").EnumerateArray()
            .Select(criterion => (criterion.GetProperty("severity").GetString(), criterion.GetProperty("windowHours").GetInt32(), criterion.GetProperty("riseAbove").GetDecimal()))
            .ShouldBe([("high", 48, 2m), ("medium", 168, 2.5m)]);
    }

    private async Task<IReadOnlyList<JsonElement>> ListAsync()
    {
        using var client = factory.CreateClient(Personas.DrLee);

        using var response = await client.GetAsync("/api/v1/observation-types", CancellationToken);

        var raw = await response.Content.ReadAsStringAsync(CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, raw);
        return [.. JsonElement.Parse(raw).GetProperty("items").EnumerateArray()];
    }
}
