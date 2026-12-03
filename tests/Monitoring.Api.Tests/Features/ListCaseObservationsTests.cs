using System.Net;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Monitoring.Api.Features.Shared;
using Monitoring.Api.Tests.Infrastructure;

namespace Monitoring.Api.Tests.Features;

/// <summary>
/// <c>GET /api/v1/cases/{caseId}/observations</c>: a case's readings, newest first, in pages, filtered by code and time
/// window. Each test uses a fresh case id, so it sees only its own readings in the shared database.
/// </summary>
[Collection(MonitoringApiTestGroup.Name)]
public sealed class ListCaseObservationsTests(MonitoringApiFactory factory)
{
    private static readonly DateTimeOffset Start = new(DateTime.UtcNow.Date.AddDays(-2), TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_PagesThroughEveryReadingNewestFirst_WithoutOverlapOrGap()
    {
        using var client = factory.CreateClient(Personas.DrLee);
        var caseId = Guid.CreateVersion7();

        // Two readings at each instant, so the id has to break ties across page boundaries.
        object[] items =
        [
            .. Enumerable.Range(0, 7).SelectMany(hour => new[]
            {
                ObservationApi.Reading(caseId, 120m + hour, Start.AddHours(hour), "8480-6", "mm[Hg]", "device"),
                ObservationApi.Reading(caseId, 80m + hour, Start.AddHours(hour), "8462-4", "mm[Hg]", "device"),
            }),
        ];
        using (var recorded = await ObservationApi.PostBatchAsync(client, items))
        {
            recorded.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var seen = new List<ObservationResponse>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await ListAsync(client, caseId, $"pageSize=4{(cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}")}");
            seen.AddRange(page.Items);
            cursor = page.NextCursor;
            page.HasMore.ShouldBe(cursor is not null);
            pages++;
        }
        while (cursor is not null);

        pages.ShouldBe(4);
        seen.Count.ShouldBe(14);
        seen.Select(observation => observation.Id).ShouldBeUnique();
        seen.Select(observation => observation.EffectiveAt).ShouldBeInOrder(SortDirection.Descending);
        seen[0].EffectiveAt.ShouldBe(Start.AddHours(6));
    }

    [IntegrationFact]
    public async Task List_ByCode_ReturnsOnlyThoseCodes()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await RecordAsync(client, caseId);

        var page = await ListAsync(client, caseId, "code=8462-4&code=8867-4");

        page.Items.Select(observation => observation.Code).Distinct().ShouldBe(["8462-4", "8867-4"], ignoreOrder: true);
        page.Items.Count.ShouldBe(6);
    }

    [IntegrationFact]
    public async Task List_ByTimeWindow_IncludesTheStartAndExcludesTheEnd()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await RecordAsync(client, caseId);

        var from = Uri.EscapeDataString(Start.AddHours(1).ToString("O"));
        var before = Uri.EscapeDataString(Start.AddHours(2).ToString("O"));
        var page = await ListAsync(client, caseId, $"effectiveFrom={from}&effectiveBefore={before}");

        page.Items.Count.ShouldBe(3);
        page.Items.ShouldAllBe(observation => observation.EffectiveAt == Start.AddHours(1));
    }

    [IntegrationFact]
    public async Task List_TimeWindowWithAnOffset_IsComparedInUtc()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await RecordAsync(client, caseId);

        // Start + 1 h, written as a time in UTC-05:00: the readings one and two hours after the start.
        var from = Uri.EscapeDataString(Start.AddHours(1).ToOffset(TimeSpan.FromHours(-5)).ToString("O"));
        var page = await ListAsync(client, caseId, $"effectiveFrom={from}");

        page.Items.Count.ShouldBe(6);
        page.Items.ShouldAllBe(observation => observation.EffectiveAt >= Start.AddHours(1));
    }

    [IntegrationFact]
    public async Task List_CaseWithoutReadings_ReturnsAnEmptyPage()
    {
        using var client = factory.CreateClient(Personas.Cora);

        var page = await ListAsync(client, Guid.CreateVersion7(), string.Empty);

        page.Items.ShouldBeEmpty();
        page.HasMore.ShouldBeFalse();
        page.NextCursor.ShouldBeNull();
    }

    [IntegrationTheory]
    [InlineData("code=2708-6", "code")]
    [InlineData("effectiveFrom=2026-12-01T10:00:00Z&effectiveBefore=2026-12-01T10:00:00Z", "effectiveBefore")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    public async Task List_InvalidParameter_Returns400OnIt(string query, string field)
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"/api/v1/cases/{Guid.CreateVersion7()}/observations?{query}", CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe([field]);
    }

    [IntegrationFact]
    public async Task List_CursorOfAnotherCase_Returns400OnCursor()
    {
        using var client = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        await RecordAsync(client, caseId);
        var cursor = (await ListAsync(client, caseId, "pageSize=1")).NextCursor.ShouldNotBeNull();

        using var response = await client.GetAsync(
            $"/api/v1/cases/{Guid.CreateVersion7()}/observations?cursor={Uri.EscapeDataString(cursor)}", CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["cursor"]);
    }

    [IntegrationFact]
    public async Task List_EmptyCaseId_Returns400()
    {
        using var client = factory.CreateClient(Personas.Cora);

        using var response = await client.GetAsync($"/api/v1/cases/{Guid.Empty}/observations", CancellationToken);

        (await ObservationApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldBe(["caseId"]);
    }

    /// <summary>Records heart rate, systolic and diastolic pressure at <see cref="Start"/>, one and two hours later.</summary>
    private static async Task RecordAsync(HttpClient client, Guid caseId)
    {
        object[] items =
        [
            .. Enumerable.Range(0, 3).SelectMany(hour => new[]
            {
                ObservationApi.Reading(caseId, 70m + hour, Start.AddHours(hour)),
                ObservationApi.Reading(caseId, 125m + hour, Start.AddHours(hour), "8480-6", "mm[Hg]"),
                ObservationApi.Reading(caseId, 80m + hour, Start.AddHours(hour), "8462-4", "mm[Hg]"),
            }),
        ];
        using var response = await ObservationApi.PostBatchAsync(client, items);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    private static async Task<PagedResponse<ObservationResponse>> ListAsync(HttpClient client, Guid caseId, string query)
    {
        using var response = await client.GetAsync($"/api/v1/cases/{caseId}/observations?{query}", CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await ObservationApi.ReadAsync<PagedResponse<ObservationResponse>>(response);
    }
}
